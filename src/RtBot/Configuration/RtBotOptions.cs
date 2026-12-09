namespace RtBot.Configuration;

/// <summary>Root configuration for the bot. Bound from the "RtBot" configuration section.</summary>
public sealed class RtBotOptions
{
    public const string SectionName = "RtBot";

    public AzureAdOptions AzureAd { get; set; } = new();
    public MediaOptions Media { get; set; } = new();
    public VoiceOptions Voice { get; set; } = new();
    public ToolsOptions Tools { get; set; } = new();
    public FacilitatorOptions Facilitator { get; set; } = new();
    public ObservabilityOptions Observability { get; set; } = new();
    public AgentIdentityOptions AgentIdentity { get; set; } = new();
    public AvatarOptions Avatar { get; set; } = new();
}

/// <summary>
/// The Agent 365 AI teammate identity: when enabled, Work IQ, mail and calendar run as the agent's
/// own Entra user account instead of a borrowed service account.
/// </summary>
public sealed class AgentIdentityOptions
{
    public bool Enabled { get; set; }

    /// <summary>Agent identity blueprint application (client) id.</summary>
    public string BlueprintId { get; set; } = string.Empty;

    /// <summary>Agent identity (child of the blueprint) client id.</summary>
    public string AgentIdentityId { get; set; } = string.Empty;

    /// <summary>Object id of the agent's user account (the AI teammate).</summary>
    public string AgentUserId { get; set; } = string.Empty;

    /// <summary>The AI teammate's mailbox, shown in logs and recaps.</summary>
    public string AgentUserUpn { get; set; } = string.Empty;

    /// <summary>Use the service-account refresh token if the agent user flow fails.</summary>
    public bool FallbackToServiceAccount { get; set; } = true;

    /// <summary>Join Teams meetings on the agent's own calendar when they start.</summary>
    public bool AutoJoinFromCalendar { get; set; } = true;

    public int CalendarPollSeconds { get; set; } = 60;

    /// <summary>Join this many minutes before the scheduled start.</summary>
    public int JoinMinutesBeforeStart { get; set; } = 1;
}

public sealed class AzureAdOptions
{
    public string TenantId { get; set; } = string.Empty;

    /// <summary>The calling bot's Entra application (client) id. Must match the Azure Bot resource's app id.</summary>
    public string AppId { get; set; } = string.Empty;

    public string AppSecret { get; set; } = string.Empty;

    /// <summary>
    /// DPAPI-protected file holding the client secret, used when <see cref="AppSecret"/> is empty.
    /// </summary>
    public string AppSecretFile { get; set; } = @"C:\rtbot\state\client.secret";

    /// <summary>Graph endpoint that outbound call creation is POSTed to.</summary>
    public string PlaceCallEndpointUrl { get; set; } = "https://graph.microsoft.com/v1.0";
}

public sealed class MediaOptions
{
    /// <summary>
    /// Public DNS name that resolves to this instance. Must exactly match the CN/SAN of
    /// <see cref="CertificateThumbprint"/> — the media platform validates it during MTLS.
    /// </summary>
    public string ServiceFqdn { get; set; } = string.Empty;

    /// <summary>Thumbprint of a public-CA certificate in LocalMachine\My. Self-signed is rejected.</summary>
    public string CertificateThumbprint { get; set; } = string.Empty;

    /// <summary>Loopback port the signalling listener binds to.</summary>
    public int SignalingInternalPort { get; set; } = 9441;

    /// <summary>Public port Teams reaches the signalling endpoint on.</summary>
    public int SignalingPublicPort { get; set; } = 443;

    /// <summary>Loopback port the native media stack binds to.</summary>
    public int MediaInternalPort { get; set; } = 8445;

    /// <summary>Public port that NATs to <see cref="MediaInternalPort"/> on this instance.</summary>
    public int MediaPublicPort { get; set; } = 8445;

    /// <summary>
    /// Per-instance ordinal, appended to the notification URL path. A media call is pinned to the
    /// VM that created it, so notifications must route back to that exact instance.
    /// </summary>
    public int InstanceOrdinal { get; set; }

    /// <summary>Receive one audio stream per speaker instead of a single mixed stream.</summary>
    public bool ReceiveUnmixedAudio { get; set; }
}

public sealed class VoiceOptions
{
    /// <summary>AI Services / Foundry resource endpoint, e.g. https://foo.cognitiveservices.azure.com.</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Optional key. When empty the bot authenticates with its managed identity.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } = "gpt-realtime-2.1";

    /// <summary>Azure neural or DragonHD voice name. Falls back to an OpenAI voice when empty.</summary>
    public string VoiceName { get; set; } = "en-GB-Ada:DragonHDLatestNeural";

    public string Instructions { get; set; } = string.Empty;

    /// <summary>
    /// Voice Live expects a canonical model id here, not an Azure deployment name. azure-speech is
    /// the default because it is the only option that accepts a phrase list, which is what makes
    /// the agent's name transcribe reliably.
    /// </summary>
    public string TranscriptionModel { get; set; } = "azure-speech";

    /// <summary>Comma-separated for multi-language auto-detect, e.g. "en-GB,fr-FR".</summary>
    public string Language { get; set; } = "en-GB";

    /// <summary>Speech-probability floor for the semantic VAD. Higher is less trigger-happy in a noisy room.</summary>
    public float VadThreshold { get; set; } = 0.6f;

    public int VadSilenceDurationMs { get; set; } = 600;

    public int VadPrefixPaddingMs { get; set; } = 300;

    /// <summary>
    /// When false the bot transcribes continuously but only answers when addressed by name.
    /// Prevents it interjecting on every pause in a multi-party meeting.
    /// </summary>
    public bool RespondToEveryTurn { get; set; }

    /// <summary>Display name announced in chat and matched as a whole word to wake the agent.</summary>
    public string AgentName { get; set; } = "Aria";

    /// <summary>
    /// Spellings the recogniser produces for the agent's name. Matched as whole words, so a
    /// common word here ("area") would make the agent answer when nobody spoke to it.
    /// </summary>
    public string[] NameAliases { get; set; } = ["aria", "arya", "ariah", "aaria", "ariya"];

    /// <summary>
    /// After the agent replies, the same speaker can follow up without repeating the name for
    /// this long. Without it every follow-up question needs "Aria," in front, which nobody does.
    /// </summary>
    public int FollowUpWindowSeconds { get; set; } = 10;

    /// <summary>Spoken while a slow tool call runs, so the meeting does not hear dead air.</summary>
    public string[] InterimResponses { get; set; } =
    [
        "Let me look that up.",
        "One moment, checking now.",
        "Just pulling that up.",
    ];

    /// <summary>How long to wait before filling the silence.</summary>
    public int InterimResponseThresholdMs { get; set; } = 1500;
}

public sealed class ToolsOptions
{
    public bool EnableWorkIq { get; set; } = true;

    public string WorkIqMcpUrl { get; set; } = "https://workiq.svc.cloud.microsoft/mcp";

    public string WorkIqScope { get; set; } = "api://workiq.svc.cloud.microsoft/WorkIQAgent.Ask";

    /// <summary>
    /// Work IQ MCP is delegated-only. A meeting bot has no interactive user, so a refresh token
    /// for a dedicated service account is cached here by <c>scripts/Connect-WorkIq.ps1</c>.
    /// </summary>
    public string TokenCachePath { get; set; } = string.Empty;

    /// <summary>Additional MCP servers to expose as tools.</summary>
    public McpServerOptions[] AdditionalServers { get; set; } = [];

    /// <summary>Post the agent's greeting, answers and recap into the meeting chat.</summary>
    public bool EnableMeetingChat { get; set; } = true;

    /// <summary>Teams app catalogue id, installed into each meeting chat so the bot can post and be @mentioned.</summary>
    public string TeamsAppCatalogId { get; set; } = string.Empty;

    /// <summary>Must equal the RSC permissions in the published app manifest, or the chat install is rejected.</summary>
    public string[] TeamsAppRscPermissions { get; set; } =
    [
        "Calls.JoinGroupCalls.Chat",
        "Calls.AccessMedia.Chat",
        "OnlineMeetingParticipant.Read.Chat",
        "ChatMessage.Send.Chat",
        "ChatMessage.Read.Chat",
    ];

    /// <summary>Bot Connector base URL for proactive messages to a meeting chat.</summary>
    public string BotServiceUrl { get; set; } = "https://smba.trafficmanager.net/teams/";
}

public sealed class McpServerOptions
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public bool RequiresDelegatedAuth { get; set; } = true;
}

/// <summary>What the agent does when someone from outside the organisation joins.</summary>
public enum ExternalParticipantPolicy
{
    /// <summary>Carry on as normal. Only appropriate for deliberately cross-tenant meetings.</summary>
    Allow,

    /// <summary>Announce it, stop reaching internal data, and keep facilitating with meeting content only.</summary>
    Restrict,

    /// <summary>Announce it and leave the call.</summary>
    Leave,
}

public sealed class FacilitatorOptions
{
    /// <summary>Speak a short introduction on joining, so nobody is surprised by an AI in the room.</summary>
    public bool AnnounceOnJoin { get; set; } = true;

    /// <summary>
    /// Sets the call's recording status, which shows every participant the recording indicator.
    /// Graph returns 403 unless the bot is registered under a compliance-recording policy.
    /// </summary>
    public bool SetRecordingStatus { get; set; }

    public ExternalParticipantPolicy ExternalParticipants { get; set; } = ExternalParticipantPolicy.Restrict;

    /// <summary>Deployment name of the text model that keeps live notes and reads the shared screen.</summary>
    public string ScribeModel { get; set; } = "gpt-5.4-mini";

    /// <summary>How often the scribe folds new conversation into the running notes.</summary>
    public int ScribeIntervalSeconds { get; set; } = 15;

    /// <summary>Speak time checks at the halfway point and shortly before the scheduled end.</summary>
    public bool ProactiveTimeChecks { get; set; } = true;

    public int WrapUpWarningMinutes { get; set; } = 5;

    /// <summary>Post notes, decisions and action items to the meeting chat when the call ends.</summary>
    public bool PostRecapOnEnd { get; set; } = true;

    /// <summary>Email summary, insights and actions to internal attendees when the call ends, from the Work IQ service account.</summary>
    public bool EmailRecapOnEnd { get; set; } = true;

    /// <summary>Participant utterances needed before a recap email is worth sending.</summary>
    public int MinTurnsForEmail { get; set; } = 3;

    /// <summary>Leave once no humans have been present for this long after attendees have arrived.</summary>
    public int LeaveWhenAloneSeconds { get; set; } = 60;

    /// <summary>How long to wait in an empty room for the first human to arrive before giving up.</summary>
    public int WaitForFirstAttendeeMinutes { get; set; } = 15;

    /// <summary>Read the shared screen when asked. Uses the scribe model's vision.</summary>
    public bool EnableScreenVision { get; set; } = true;

    /// <summary>Instance profile name: <c>profiles/&lt;name&gt;.md</c> in the custom or built-in skills folder.</summary>
    public string Profile { get; set; } = "default";

    /// <summary>Look things up in Work IQ in the background when the discussion would benefit, and show them on the tile.</summary>
    public bool LiveKnowledge { get; set; } = true;

    /// <summary>Minimum gap between background lookups, so the tile isn't flooded.</summary>
    public int KnowledgeCooldownSeconds { get; set; } = 15;

    /// <summary>Custom skills and profiles, outside the app folder so redeploys keep them.</summary>
    public string CustomSkillsPath { get; set; } = @"C:\rtbot\skills";
}

public sealed class ObservabilityOptions
{
    /// <summary>Export spans to the Agent 365 backend (M365 admin center, Purview, Defender).</summary>
    public bool EnableAgent365 { get; set; } = true;

    public string TenantId { get; set; } = string.Empty;

    /// <summary>Entra Agent ID, or the agent's app id when no blueprint has been minted.</summary>
    public string AgentId { get; set; } = string.Empty;

    public string BlueprintId { get; set; } = string.Empty;

    /// <summary>Client id used to acquire the observability exporter token.</summary>
    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string ApplicationInsightsConnectionString { get; set; } = string.Empty;
}

/// <summary>
/// Optional D-ID humanoid avatar integration for the Copilot Managed Runtime companion workspace.
/// When unconfigured, the console falls back cleanly to the 60fps GSAP radial voice aura.
/// </summary>
public sealed class AvatarOptions
{
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>DPAPI-encrypted D-ID Basic API key (`username:password`) stored on the host.</summary>
    public string ApiKeyFile { get; set; } = @"C:\rtbot\state\did.secret";

    /// <summary>Optional pre-provisioned D-ID Agent ID (`agt_...`).</summary>
    public string AgentId { get; set; } = string.Empty;

    /// <summary>Optional Companion App URL (for example a deployed Copilot Managed Runtime app URL).</summary>
    public string CompanionAppUrl { get; set; } = string.Empty;

    /// <summary>DPAPI-encrypted per-host showcase key allowing authorised standalone/CMR preview sessions.</summary>
    public string ShowcaseKeyFile { get; set; } = @"C:\rtbot\state\showcase.secret";

    /// <summary>Microsoft Azure Neural voice used by D-ID so the avatar matches Aria's Ada HD persona.</summary>
    public string VoiceId { get; set; } = "en-GB-AdaMultilingualNeural";

    /// <summary>Explicit origins allowed when minting short-lived D-ID client keys.</summary>
    public string[] AllowedDomains { get; set; } = [];

    /// <summary>
    /// Show the D-ID avatar as the bot's video tile in Teams, speaking Aria's replies. Needs the
    /// D-ID key, an Expressive agent and the Python avatar bridge. Falls back to the rendered tile.
    /// </summary>
    public bool TeamsTile { get; set; } = true;

    /// <summary>Python 3.9+ with the <c>livekit</c> package, used to run the avatar bridge.</summary>
    public string PythonPath { get; set; } = "python";

    /// <summary>Path to <c>aria_avatar_bridge.py</c>. Empty means the copy published beside the bot.</summary>
    public string BridgeScript { get; set; } = string.Empty;

    /// <summary>If the avatar has not started speaking this long after text is sent, fall back for the call.</summary>
    public int TeamsSpeakTimeoutSeconds { get; set; } = 8;

    /// <summary>Times a failed avatar is reconnected during one call before the rendered tile stays (0 to 3).</summary>
    public int TeamsMaxRestarts { get; set; } = 3;
}
