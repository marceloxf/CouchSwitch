using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace CouchSwitch.Services;

/// <summary>
/// Renders the monochrome monitor-inside-TV icon in memory with 4x supersampling
/// so WindowIcon and TrayIcon work identically on Linux and Windows without System.Drawing.
/// </summary>
public static class MonochromeIconGenerator
{
    public static WindowIcon CreateAppWindowIcon()
    {
        using var ms = new MemoryStream();
        using var bmp = RenderBitmap(64);
        bmp.Save(ms);
        ms.Position = 0;
        return new WindowIcon(ms);
    }

    private static WriteableBitmap RenderBitmap(int size)
    {
        const int ss = 4;
        int hi = size * ss;
        byte[] hiBuf = new byte[hi * hi * 4]; // BGRA

        // Fill rounded matte-black badge (#0A0A0A)
        FillRoundedRect(hiBuf, hi, 2 * ss, 2 * ss, 60 * ss, 60 * ss, 10 * ss, 10, 10, 10, 255);

        // Outer widescreen TV frame (#EDEDED)
        StrokeRoundedRect(hiBuf, hi, 8 * ss, 13 * ss, 48 * ss, 32 * ss, 4 * ss, 3.6f * ss, 237, 237, 237, 255);

        // Angled TV feet
        DrawThickLine(hiBuf, hi, 19 * ss, 46 * ss, 15 * ss, 52 * ss, 3.4f * ss, 237, 237, 237, 255);
        DrawThickLine(hiBuf, hi, 45 * ss, 46 * ss, 49 * ss, 52 * ss, 3.4f * ss, 237, 237, 237, 255);

        // Inner desk monitor frame
        StrokeRoundedRect(hiBuf, hi, 21 * ss, 21 * ss, 22 * ss, 14 * ss, 3 * ss, 3.0f * ss, 237, 237, 237, 255);

        // Monitor central stand resting on TV inner bottom edge
        DrawThickLine(hiBuf, hi, 32 * ss, 35 * ss, 32 * ss, 43 * ss, 3.0f * ss, 237, 237, 237, 255);
        FillRoundedRect(hiBuf, hi, 26 * ss, 41 * ss, 12 * ss, 3 * ss, 1 * ss, 237, 237, 237, 255);

        // Downsample 4x4 -> 1x1
        var bmp = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        int stride = fb.RowBytes;
        byte[] outBuf = new byte[stride * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int b = 0, g = 0, r = 0, a = 0;
                for (int sy = 0; sy < ss; sy++)
                {
                    int row = (y * ss + sy) * hi;
                    for (int sx = 0; sx < ss; sx++)
                    {
                        int idx = (row + x * ss + sx) * 4;
                        b += hiBuf[idx];
                        g += hiBuf[idx + 1];
                        r += hiBuf[idx + 2];
                        a += hiBuf[idx + 3];
                    }
                }
                int count = ss * ss;
                int dIdx = y * stride + x * 4;
                outBuf[dIdx] = (byte)(b / count);
                outBuf[dIdx + 1] = (byte)(g / count);
                outBuf[dIdx + 2] = (byte)(r / count);
                outBuf[dIdx + 3] = (byte)(a / count);
            }
        }
        Marshal.Copy(outBuf, 0, fb.Address, outBuf.Length);
        return bmp;
    }

    private static float SdRoundedBox(float px, float py, float cx, float cy, float hw, float hh, float r)
    {
        float qx = MathF.Abs(px - cx) - hw + r;
        float qy = MathF.Abs(py - cy) - hh + r;
        float ox = MathF.Max(qx, 0);
        float oy = MathF.Max(qy, 0);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0) - r;
    }

    private static void FillRoundedRect(byte[] buf, int stride, float x, float y, float w, float h, float r, byte cr, byte cg, byte cb, byte ca)
    {
        float cx = x + w * 0.5f, cy = y + h * 0.5f;
        float hw = w * 0.5f, hh = h * 0.5f;
        int minX = Math.Max(0, (int)(x - 2));
        int maxX = Math.Min(stride - 1, (int)(x + w + 2));
        int minY = Math.Max(0, (int)(y - 2));
        int maxY = Math.Min(stride - 1, (int)(y + h + 2));

        for (int py = minY; py <= maxY; py++)
        {
            for (int px = minX; px <= maxX; px++)
            {
                if (SdRoundedBox(px + 0.5f, py + 0.5f, cx, cy, hw, hh, r) <= 0)
                    SetPixel(buf, stride, px, py, cr, cg, cb, ca);
            }
        }
    }

    private static void StrokeRoundedRect(byte[] buf, int stride, float x, float y, float w, float h, float r, float thickness, byte cr, byte cg, byte cb, byte ca)
    {
        float cx = x + w * 0.5f, cy = y + h * 0.5f;
        float hw = w * 0.5f, hh = h * 0.5f;
        float halfT = thickness * 0.5f;
        int pad = (int)MathF.Ceiling(halfT) + 2;
        int minX = Math.Max(0, (int)x - pad);
        int maxX = Math.Min(stride - 1, (int)(x + w) + pad);
        int minY = Math.Max(0, (int)y - pad);
        int maxY = Math.Min(stride - 1, (int)(y + h) + pad);

        for (int py = minY; py <= maxY; py++)
        {
            for (int px = minX; px <= maxX; px++)
            {
                float d = MathF.Abs(SdRoundedBox(px + 0.5f, py + 0.5f, cx, cy, hw, hh, r));
                if (d <= halfT)
                    SetPixel(buf, stride, px, py, cr, cg, cb, ca);
            }
        }
    }

    private static void DrawThickLine(byte[] buf, int stride, float x1, float y1, float x2, float y2, float thickness, byte cr, byte cg, byte cb, byte ca)
    {
        float halfT = thickness * 0.5f;
        float dx = x2 - x1, dy = y2 - y1;
        float lenSq = dx * dx + dy * dy;
        int pad = (int)MathF.Ceiling(halfT) + 2;
        int minX = Math.Max(0, (int)MathF.Min(x1, x2) - pad);
        int maxX = Math.Min(stride - 1, (int)MathF.Max(x1, x2) + pad);
        int minY = Math.Max(0, (int)MathF.Min(y1, y2) - pad);
        int maxY = Math.Min(stride - 1, (int)MathF.Max(y1, y2) + pad);

        for (int py = minY; py <= maxY; py++)
        {
            for (int px = minX; px <= maxX; px++)
            {
                float t = lenSq > 0 ? Math.Clamp(((px + 0.5f - x1) * dx + (py + 0.5f - y1) * dy) / lenSq, 0f, 1f) : 0f;
                float projX = x1 + t * dx;
                float projY = y1 + t * dy;
                float distSq = (px + 0.5f - projX) * (px + 0.5f - projX) + (py + 0.5f - projY) * (py + 0.5f - projY);
                if (distSq <= halfT * halfT)
                    SetPixel(buf, stride, px, py, cr, cg, cb, ca);
            }
        }
    }

    private static void SetPixel(byte[] buf, int stride, int x, int y, byte r, byte g, byte b, byte a)
    {
        int idx = (y * stride + x) * 4;
        buf[idx] = b;
        buf[idx + 1] = g;
        buf[idx + 2] = r;
        buf[idx + 3] = a;
    }
}
