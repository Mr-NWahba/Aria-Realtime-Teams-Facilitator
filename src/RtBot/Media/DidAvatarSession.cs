using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RtBot.Configuration;

namespace RtBot.Media;

/// <summary>What the voice bridge needs from a talking face: is it up, speak this, stop.</summary>
public interface IAvatarFace
{
    /// <summary>True while video is arriving and speech can be handed over.</summary>
    bool IsLive { get; }

    /// <summary>True from the moment text is handed over until the avatar has nothing left to say.</summary>
    bool IsBusy { get; }

    /// <summary>Raised when the face stops working mid-call, so held audio can be played instead.</summary>
    event Action? Failed;

    /// <summary>Speaks a piece of the reply. Audio comes back through the pacer under <paramref name="itemId"/>.</summary>
    void Speak(string itemId, string text);

    /// <summary>Stops talking at once and drops anything queued or still arriving.</summary>
    void Interrupt();

    /// <summary>True once any of the avatar's audio for this reply has gone to the meeting.</summary>
    bool HasSpoken(string itemId);
}

/// <summary>
/// Aria's D-ID face in a Teams call. Creates a D-ID Expressive agent session on the host,
/// runs <c>src/RtBot/avatar-bridge/aria_avatar_bridge.py</c> to join its LiveKit room, and turns
/// what comes back into Teams tile frames (<see cref="TryGetFrame"/>) and paced audio.
/// </summary>
/// <remarks>
/// The D-ID API key stays in this process. The helper receives only the session's short-lived
/// LiveKit URL and token, over stdin. Anything that goes wrong leaves <see cref="IsLive"/> false,
/// and the call carries on with the rendered facilitator tile and Voice Live's own voice.
/// </remarks>
public sealed class DidAvatarSession : IAvatarFace, IAsyncDisposable
{
    private const string DidBaseUrl = "https://api.d-id.com";
    private const int MaxPayload = 16 * 1024 * 1024;
    private static readonly TimeSpan FrameFreshness = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HealthyRun = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan[] RestartDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(45)];

    private readonly AvatarOptions _options;
    private readonly string _apiKey;
    private readonly string _agentId;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _stdinGate = new();
    private readonly object _frameGate = new();
    private readonly Nv12Scaler _scaler = new();

    private OutboundAudioPacer? _pacer;
    private Task? _supervisor;
    private Process? _helper;
    private volatile bool _connected;
    private volatile bool _busy;
    private volatile bool _muted;
    private volatile string? _itemId;
    private volatile string? _spokenItem;

    // One frame buffer, reused, guarded by _frameGate: the reader copies in, the tile pump scales out.
    private byte[] _frame = [];
    private int _frameW, _frameH;
    private long _frameAt;
    private long _liveSince;

    private long _busyUntilTicks;
    private long _speakSentTicks;
    private int _failedRaised;

    private DidAvatarSession(AvatarOptions options, string apiKey, string agentId, IHttpClientFactory httpFactory, ILogger logger)
    {
        _options = options;
        _apiKey = apiKey;
        _agentId = agentId;
        _httpFactory = httpFactory;
        _logger = logger;
    }

    public event Action? Failed;

    /// <summary>Plain-words state for diagnostics: starting, live, fallback.</summary>
    public string State { get; private set; } = "starting";

    public bool IsLive
    {
        get
        {
            long at = Interlocked.Read(ref _frameAt);
            return _connected && at != 0 && Stopwatch.GetElapsedTime(at) < FrameFreshness;
        }
    }

    public bool IsBusy => _busy && IsLive && Environment.TickCount64 < Interlocked.Read(ref _busyUntilTicks);

    public bool HasSpoken(string itemId) => itemId == _spokenItem;

    /// <summary>
    /// A face for this call, or null when the Teams avatar is switched off or there is no D-ID key
    /// or agent on this host. Null means the call uses the rendered tile, exactly as before.
    /// </summary>
    public static DidAvatarSession? TryCreate(AvatarOptions options, IHttpClientFactory httpFactory, ILogger logger)
    {
        if (!options.TeamsTile)
        {
            return null;
        }

        string? key = ResolveApiKey(options, logger);
        if (key is null)
        {
            return null;
        }

        string? agentId = ResolveAgentId(options);
        if (agentId is null)
        {
            logger.LogWarning(
                "D-ID key is set but no agent id is known, so Teams shows the rendered tile. Set Avatar:AgentId, " +
                "or open the companion console once so it creates Aria's agent.");
            return null;
        }

        string script = ResolveScript(options);
        if (!File.Exists(script))
        {
            logger.LogWarning("Avatar bridge script not found at {Script}, so Teams shows the rendered tile.", script);
            return null;
        }

        return new DidAvatarSession(options, key, agentId, httpFactory, logger);
    }

    /// <summary>Gives the face somewhere to send its voice. Call before <see cref="Start"/>.</summary>
    public void Attach(OutboundAudioPacer pacer) => _pacer = pacer;

    /// <summary>Connects in the background. The call does not wait for the avatar.</summary>
    public void Start() => _supervisor = Task.Run(() => SuperviseAsync(_cts.Token), CancellationToken.None);

    /// <summary>The newest avatar frame fitted to the tile, or null when the rendered tile should show.</summary>
    public byte[]? TryGetFrame(int width, int height)
    {
        if (!IsLive)
        {
            return null;
        }

        lock (_frameGate)
        {
            if (_frameW == 0)
            {
                return null;
            }

            try
            {
                return _scaler.Scale(_frame, _frameW, _frameH, width, height);
            }
            catch (ArgumentException ex)
            {
                _logger.LogDebug(ex, "Avatar frame could not be scaled.");
                return null;
            }
        }
    }

    public void Speak(string itemId, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _itemId = itemId;
        _muted = false;
        _busy = true;
        ExtendBusy(text.Length);
        Send(new JsonObject { ["cmd"] = "speak", ["text"] = text });
    }

    public void Interrupt()
    {
        // Audio D-ID already produced for this reply is still in flight; drop it until the next Speak.
        _muted = true;
        _busy = false;
        Interlocked.Exchange(ref _busyUntilTicks, 0);
        Interlocked.Exchange(ref _speakSentTicks, 0);
        Send(new JsonObject { ["cmd"] = "interrupt" });
    }

    /// <summary>An upper bound on how long the avatar can be busy, in case an "idle" event is lost.</summary>
    private void ExtendBusy(int characters)
    {
        long until = Environment.TickCount64 + 5000 + (characters * 120L);
        long current = Interlocked.Read(ref _busyUntilTicks);
        Interlocked.Exchange(ref _busyUntilTicks, Math.Max(until, current));
    }

    private async Task SuperviseAsync(CancellationToken cancellationToken)
    {
        int restarts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            Interlocked.Exchange(ref _liveSince, 0);
            try
            {
                State = "starting";
                await RunOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                GoDark();
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "D-ID avatar stopped; Teams shows the rendered tile.");
            }

            // A session that ran well for a while earns a fresh set of retries: D-ID ending an
            // idle session an hour in should not count against the next drop.
            long liveSince = Interlocked.Read(ref _liveSince);
            if (liveSince != 0 && Stopwatch.GetElapsedTime(liveSince) > HealthyRun)
            {
                restarts = 0;
            }

            GoDark();
            if (restarts >= Math.Min(_options.TeamsMaxRestarts, RestartDelays.Length))
            {
                State = "fallback";
                _logger.LogWarning("D-ID avatar gave up after {Restarts} restarts; the rendered tile stays for this call.", restarts);
                return;
            }

            try
            {
                await Task.Delay(RestartDelays[restarts++], cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        (string url, string token) = await CreateSessionAsync(cancellationToken).ConfigureAwait(false);

        string script = ResolveScript(_options);
        ProcessStartInfo psi = new(_options.PythonPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(script) ?? AppContext.BaseDirectory,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add(script);

        using Process helper = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {_options.PythonPath}.");
        _helper = helper;
        helper.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                _logger.LogInformation("{Line}", e.Data);
            }
        };
        helper.BeginErrorReadLine();

        Task reader = Task.CompletedTask;
        Task watchdog = Task.CompletedTask;
        try
        {
            Send(new JsonObject { ["cmd"] = "connect", ["url"] = url, ["token"] = token });

            using CancellationTokenSource watch = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            reader = ReadAsync(helper.StandardOutput.BaseStream, watch.Token);
            watchdog = WatchdogAsync(watch.Token);
            await Task.WhenAny(reader, watchdog).ConfigureAwait(false);
            await watch.CancelAsync().ConfigureAwait(false);
        }
        finally
        {
            // Stop the helper before waiting on the reader: a pipe read already blocked on a silent
            // helper does not reliably see cancellation, but it ends as soon as the process does.
            await StopHelperAsync(helper).ConfigureAwait(false);
            _helper = null;
            await Task.WhenAll(
                reader.ContinueWith(_ => { }, TaskScheduler.Default),
                watchdog.ContinueWith(_ => { }, TaskScheduler.Default)).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (watchdog.IsFaulted)
        {
            throw watchdog.Exception!.GetBaseException();
        }

        if (reader.IsFaulted)
        {
            throw reader.Exception!.GetBaseException();
        }
    }

    private async Task<(string Url, string Token)> CreateSessionAsync(CancellationToken cancellationToken)
    {
        HttpClient http = _httpFactory.CreateClient(nameof(DidAvatarSession));
        string encoded = _apiKey.Contains(':', StringComparison.Ordinal)
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(_apiKey))
            : _apiKey;

        using HttpRequestMessage request = new(HttpMethod.Post, $"{DidBaseUrl}/v2/agents/{Uri.EscapeDataString(_agentId)}/sessions")
        {
            Content = new StringContent("""{"session_type":"interactive"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            // 404 or 400 here usually means the saved agent is not an Expressive one; only those stream through LiveKit.
            throw new InvalidOperationException($"D-ID session create returned HTTP {(int)response.StatusCode}. Is agent {_agentId} an Expressive agent?");
        }

        JsonNode? json = JsonNode.Parse(body);
        string? url = json?["session_url"]?.GetValue<string>();
        string? token = json?["session_token"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("D-ID session response had no session_url or session_token.");
        }

        return (url, token);
    }

    private async Task ReadAsync(Stream stdout, CancellationToken cancellationToken)
    {
        byte[] header = new byte[5];
        byte[] scratch = new byte[64 * 1024];
        while (true)
        {
            await stdout.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
            if (length < 0 || length > MaxPayload)
            {
                throw new InvalidDataException($"Avatar bridge sent a {length}-byte frame.");
            }

            if (scratch.Length < length)
            {
                scratch = new byte[length];
            }

            await stdout.ReadExactlyAsync(scratch.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            if (!Dispatch((char)header[0], scratch.AsSpan(0, length)))
            {
                return;
            }
        }
    }

    /// <summary>Handles one message from the helper. Returns false when the helper says it is finished.</summary>
    private bool Dispatch(char kind, ReadOnlySpan<byte> payload)
    {
        int length = payload.Length;
        switch (kind)
        {
            case 'V' when length >= 4:
                OnVideo(payload);
                break;

            case 'A' when length == AudioConstants.FrameSizeBytes:
                if (!_muted && _itemId is { } item)
                {
                    Interlocked.Exchange(ref _speakSentTicks, 0);
                    _spokenItem = item;
                    _pacer?.Enqueue(item, payload);
                }

                break;

            case 'E':
                return OnEvent(payload);
        }

        return true;
    }

    private void OnVideo(ReadOnlySpan<byte> payload)
    {
        int w = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        int h = BinaryPrimitives.ReadUInt16LittleEndian(payload[2..]);
        int size = Nv12Scaler.FrameLength(w, h);
        if (w == 0 || h == 0 || payload.Length - 4 < size)
        {
            return;
        }

        lock (_frameGate)
        {
            if (_frame.Length < size)
            {
                _frame = new byte[size];
            }

            payload.Slice(4, size).CopyTo(_frame);
            _frameW = w;
            _frameH = h;
        }

        long now = Stopwatch.GetTimestamp();
        Interlocked.Exchange(ref _frameAt, now);
        if (_connected && State != "live")
        {
            State = "live";
            Interlocked.CompareExchange(ref _liveSince, now, 0);
            _logger.LogInformation("D-ID avatar is live on the Teams tile ({Width}x{Height}).", w, h);
        }
    }

    /// <summary>Returns false when the helper says it is finished.</summary>
    private bool OnEvent(ReadOnlySpan<byte> payload)
    {
        JsonNode? json;
        try
        {
            json = JsonNode.Parse(payload);
        }
        catch (JsonException)
        {
            return true;
        }

        string? name = json?["event"]?.GetValue<string>();
        switch (name)
        {
            case "connected":
                _connected = true;
                Interlocked.Exchange(ref _failedRaised, 0);
                break;
            case "sent":
                // The helper sends held sentences when the previous clip is done; each must start speaking in time.
                // Also re-marks busy, in case an "idle" for the previous clip crossed a new Speak in the pipe.
                if (!_muted)
                {
                    _busy = true;
                    Interlocked.CompareExchange(ref _speakSentTicks, Environment.TickCount64, 0);
                }
                break;
            case "idle":
                _busy = false;
                break;
            case "error":
                _logger.LogWarning("D-ID avatar reported an error: {Detail}", json?["detail"]?.GetValue<string>());
                break;
            case "closed":
                _logger.LogInformation("D-ID avatar session closed: {Reason}", json?["reason"]?.GetValue<string>());
                return false;
        }

        return true;
    }

    /// <summary>Gives up on a session that connects but never shows video, or takes text and never speaks.</summary>
    private async Task WatchdogAsync(CancellationToken cancellationToken)
    {
        long started = Environment.TickCount64;
        long speakTimeout = Math.Max(2, _options.TeamsSpeakTimeoutSeconds) * 1000L;
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            long now = Environment.TickCount64;
            long frameAt = Interlocked.Read(ref _frameAt);
            if (frameAt == 0 && now - started > 30_000)
            {
                throw new TimeoutException("D-ID avatar sent no video within 30 seconds.");
            }

            long sent = Interlocked.Read(ref _speakSentTicks);
            if (sent != 0 && now - sent > speakTimeout)
            {
                throw new TimeoutException($"D-ID avatar did not start speaking within {speakTimeout / 1000} seconds.");
            }

            if (_connected && frameAt != 0 && Stopwatch.GetElapsedTime(frameAt) > TimeSpan.FromSeconds(10))
            {
                throw new TimeoutException("D-ID avatar video stopped for 10 seconds.");
            }
        }
    }

    private void GoDark()
    {
        bool wasLive = _connected;
        _connected = false;
        _busy = false;
        Interlocked.Exchange(ref _frameAt, 0);
        Interlocked.Exchange(ref _busyUntilTicks, 0);
        Interlocked.Exchange(ref _speakSentTicks, 0);
        if (wasLive && Interlocked.Exchange(ref _failedRaised, 1) == 0)
        {
            try
            {
                Failed?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Avatar fallback handler failed.");
            }
        }
    }

    private void Send(JsonObject command)
    {
        Process? helper = _helper;
        if (helper is null)
        {
            return;
        }

        try
        {
            lock (_stdinGate)
            {
                helper.StandardInput.WriteLine(command.ToJsonString());
                helper.StandardInput.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "Avatar bridge did not take a command.");
        }
    }

    private async Task StopHelperAsync(Process helper)
    {
        try
        {
            if (helper.HasExited)
            {
                return;
            }

            try
            {
                lock (_stdinGate)
                {
                    helper.StandardInput.WriteLine("""{"cmd":"close"}""");
                    helper.StandardInput.Close();
                }
            }
            catch (IOException)
            {
                // Its stdin is already gone; fall through to the wait and the kill.
            }

            using CancellationTokenSource grace = new(TimeSpan.FromSeconds(3));
            try
            {
                await helper.WaitForExitAsync(grace.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                helper.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _logger.LogDebug(ex, "Avatar bridge stop failed.");
        }
    }

    private static string? ResolveApiKey(AvatarOptions options, ILogger logger)
    {
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            return options.ApiKey.Trim();
        }

        if (OperatingSystem.IsWindows())
        {
            string? fromDisk = ProtectedSecretFile.TryRead(options.ApiKeyFile, logger);
            if (!string.IsNullOrWhiteSpace(fromDisk))
            {
                return fromDisk.Trim();
            }
        }

        string? env = Environment.GetEnvironmentVariable("DID_API_KEY");
        return string.IsNullOrWhiteSpace(env) ? null : env.Trim();
    }

    /// <summary>The configured agent, else the one the companion console created and saved beside the key.</summary>
    private static string? ResolveAgentId(AvatarOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.AgentId))
        {
            return options.AgentId.Trim();
        }

        string? dir = Path.GetDirectoryName(options.ApiKeyFile);
        string path = Path.Combine(string.IsNullOrEmpty(dir) ? AppContext.BaseDirectory : dir, "did-agent.id");
        if (!File.Exists(path))
        {
            return null;
        }

        string saved = File.ReadAllText(path).Trim();
        return saved.Length == 0 ? null : saved;
    }

    private static string ResolveScript(AvatarOptions options) =>
        string.IsNullOrWhiteSpace(options.BridgeScript)
            ? Path.Combine(AppContext.BaseDirectory, "avatar-bridge", "aria_avatar_bridge.py")
            : options.BridgeScript;

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_supervisor is not null)
        {
            try
            {
                await _supervisor.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Never leave a helper holding the D-ID room open (and billing) after the call.
                _logger.LogWarning("Avatar supervisor did not stop in time; killing the avatar bridge.");
                try
                {
                    _helper?.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    _logger.LogDebug(ex, "Avatar bridge was already gone.");
                }
            }
        }
    }
}
