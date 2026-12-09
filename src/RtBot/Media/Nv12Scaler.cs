namespace RtBot.Media;

/// <summary>
/// Fits an NV12 frame of any size into the Teams tile size, keeping its shape, on a background
/// that matches the D-ID avatar's own (#0A0D12) so the bars are invisible.
/// </summary>
/// <remarks>
/// Luma is scaled bilinearly (it carries the detail the eye sees, the face and the lips),
/// chroma by nearest neighbour at half resolution. Lookup tables are rebuilt only when the
/// source or target size changes, and the output buffer is reused: the caller copies it into
/// unmanaged memory before the next call.
/// </remarks>
internal sealed class Nv12Scaler
{
    // #0A0D12 in BT.601 limited range, the same conversion FacilitatorTileRenderer uses.
    internal const byte BackgroundY = 27;
    internal const byte BackgroundU = 131;
    internal const byte BackgroundV = 126;

    private int _sw, _sh, _dw, _dh;
    private int _fw, _fh, _ox, _oy;
    private int[] _x0 = [], _x1 = [], _wx = [];
    private int[] _y0 = [], _y1 = [], _wy = [];
    private int[] _cx = [], _cy = [];
    private byte[] _out = [];

    /// <summary>Bytes in an NV12 frame of this size, as LiveKit lays it out (odd sizes round up).</summary>
    public static int FrameLength(int width, int height) =>
        (width * height) + (((width + 1) / 2) * ((height + 1) / 2) * 2);

    public byte[] Scale(ReadOnlySpan<byte> src, int sw, int sh, int dw, int dh)
    {
        if (sw <= 0 || sh <= 0 || src.Length < FrameLength(sw, sh))
        {
            throw new ArgumentException($"NV12 source of {src.Length} bytes is too small for {sw}x{sh}.", nameof(src));
        }

        if (sw != _sw || sh != _sh || dw != _dw || dh != _dh)
        {
            Layout(sw, sh, dw, dh);
        }

        byte[] dst = _out;
        int sChromaStride = ((sw + 1) / 2) * 2;
        ReadOnlySpan<byte> sy = src[..(sw * sh)];
        ReadOnlySpan<byte> suv = src[(sw * sh)..];

        for (int y = 0; y < _fh; y++)
        {
            ReadOnlySpan<byte> r0 = sy.Slice(_y0[y] * sw, sw);
            ReadOnlySpan<byte> r1 = sy.Slice(_y1[y] * sw, sw);
            int wy = _wy[y];
            int iy = 256 - wy;
            int row = ((_oy + y) * dw) + _ox;
            for (int x = 0; x < _fw; x++)
            {
                int a = _x0[x], b = _x1[x], wx = _wx[x], ix = 256 - wx;
                int top = (r0[a] * ix) + (r0[b] * wx);
                int bottom = (r1[a] * ix) + (r1[b] * wx);
                dst[row + x] = (byte)(((top * iy) + (bottom * wy) + 32768) >> 16);
            }
        }

        int dUv = dw * dh;
        int cfw = _fw / 2, cfh = _fh / 2, cox = _ox / 2, coy = _oy / 2;
        for (int y = 0; y < cfh; y++)
        {
            ReadOnlySpan<byte> r = suv.Slice(_cy[y] * sChromaStride, sChromaStride);
            int row = dUv + ((coy + y) * dw) + (cox * 2);
            for (int x = 0; x < cfw; x++)
            {
                int s = _cx[x] * 2;
                dst[row + (x * 2)] = r[s];
                dst[row + (x * 2) + 1] = r[s + 1];
            }
        }

        return dst;
    }

    private void Layout(int sw, int sh, int dw, int dh)
    {
        _sw = sw; _sh = sh; _dw = dw; _dh = dh;

        double scale = Math.Min((double)dw / sw, (double)dh / sh);
        _fw = Math.Clamp((int)Math.Round(sw * scale / 2) * 2, 2, dw);
        _fh = Math.Clamp((int)Math.Round(sh * scale / 2) * 2, 2, dh);
        _ox = ((dw - _fw) / 4) * 2;
        _oy = ((dh - _fh) / 4) * 2;

        (_x0, _x1, _wx) = Taps(sw, _fw);
        (_y0, _y1, _wy) = Taps(sh, _fh);
        _cx = Nearest((sw + 1) / 2, _fw / 2);
        _cy = Nearest((sh + 1) / 2, _fh / 2);

        _out = new byte[dw * dh * 3 / 2];
        _out.AsSpan(0, dw * dh).Fill(BackgroundY);
        Span<byte> uv = _out.AsSpan(dw * dh);
        for (int i = 0; i + 1 < uv.Length; i += 2)
        {
            uv[i] = BackgroundU;
            uv[i + 1] = BackgroundV;
        }
    }

    private static (int[] I0, int[] I1, int[] W) Taps(int source, int target)
    {
        int[] i0 = new int[target], i1 = new int[target], w = new int[target];
        double ratio = (double)source / target;
        for (int d = 0; d < target; d++)
        {
            double s = Math.Clamp(((d + 0.5) * ratio) - 0.5, 0, source - 1);
            int f = (int)s;
            i0[d] = f;
            i1[d] = Math.Min(f + 1, source - 1);
            w[d] = (int)Math.Round((s - f) * 256);
        }

        return (i0, i1, w);
    }

    private static int[] Nearest(int source, int target)
    {
        int[] map = new int[target];
        for (int d = 0; d < target; d++)
        {
            map[d] = Math.Min((int)((d + 0.5) * source / target), source - 1);
        }

        return map;
    }
}
