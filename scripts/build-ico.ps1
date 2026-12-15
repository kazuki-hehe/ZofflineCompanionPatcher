param(
    [string]$SrcPng = (Join-Path $PSScriptRoot "..\Assets\source-icon.png"),
    [string]$IcoOut = (Join-Path $PSScriptRoot "..\Assets\app.ico"),
    [string]$PngOut = (Join-Path $PSScriptRoot "..\Assets\app.png"),
    [string]$MarkPngOut = (Join-Path $PSScriptRoot "..\Assets\app-mark.png"),
    [double]$CornerRatio = 0.22,
    [int]$MarkSize = 128
)

Add-Type -AssemblyName System.Drawing

$code = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class BrandIcon
{
    public static Bitmap Load(string path)
    {
        using (var raw = new Bitmap(path))
        {
            var bmp = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(raw, new Rectangle(0, 0, raw.Width, raw.Height));
            }
            return bmp;
        }
    }

    // Full artwork scaled to side x side, then a rounded-corner alpha mask.
    static Bitmap Scale(Bitmap src, int side, double cornerRatio)
    {
        var bmp = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, side, side), new Rectangle(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
        }
        ApplyCornerMask(bmp, side, cornerRatio);
        return bmp;
    }

    static void ApplyCornerMask(Bitmap bmp, int side, double cornerRatio)
    {
        float r = (float)(side * cornerRatio);
        float d = r * 2f;
        var mask = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(mask))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var gp = new GraphicsPath())
            {
                gp.AddArc(0, 0, d, d, 180, 90);
                gp.AddArc(side - d, 0, d, d, 270, 90);
                gp.AddArc(side - d, side - d, d, d, 0, 90);
                gp.AddArc(0, side - d, d, d, 90, 90);
                gp.CloseFigure();
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, gp);
            }
        }

        var rect = new Rectangle(0, 0, side, side);
        var dA = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var dB = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(dA.Stride) * side;
            var bufA = new byte[bytes];
            var bufB = new byte[bytes];
            System.Runtime.InteropServices.Marshal.Copy(dA.Scan0, bufA, 0, bytes);
            System.Runtime.InteropServices.Marshal.Copy(dB.Scan0, bufB, 0, bytes);
            for (int i = 3; i < bytes; i += 4)
                bufA[i] = (byte)(bufA[i] * bufB[i] / 255);
            System.Runtime.InteropServices.Marshal.Copy(bufA, 0, dA.Scan0, bytes);
        }
        finally
        {
            bmp.UnlockBits(dA);
            mask.UnlockBits(dB);
        }
        mask.Dispose();
    }

    static byte[] ToDib(Bitmap bmp, int s)
    {
        var outMs = new MemoryStream();
        var bw = new BinaryWriter(outMs);
        int maskRow = ((s + 31) / 32) * 4;
        bw.Write(40); bw.Write(s); bw.Write(s * 2); bw.Write((ushort)1); bw.Write((ushort)32);
        bw.Write(0); bw.Write(s * s * 4 + maskRow * s); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

        var data = bmp.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var row = new byte[s * 4];
        var alphas = new byte[s * s];
        for (int y = 0; y < s; y++)
        {
            int srcRow = (s - 1 - y) * data.Stride;
            System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, srcRow), row, 0, s * 4);
            bw.Write(row);
            for (int x = 0; x < s; x++) alphas[y * s + x] = row[x * 4 + 3];
        }
        bmp.UnlockBits(data);

        // AND mask: 1 = transparent, so rounded corners also vanish on legacy renderers.
        var mask = new byte[maskRow * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
                if (alphas[y * s + x] < 128) mask[y * maskRow + (x >> 3)] |= (byte)(0x80 >> (x & 7));
        bw.Write(mask);
        bw.Flush();
        return outMs.ToArray();
    }

    public static string Build(string srcPath, string icoPath, string pngPath, string markPngPath, double cornerRatio, int markSize)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        var blobs = new List<byte[]>();
        using (var src = Load(srcPath))
        {
            foreach (int s in sizes)
            {
                using (var bmp = Scale(src, s, cornerRatio))
                {
                    if (s >= 128) { using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); blobs.Add(ms.ToArray()); } }
                    else { blobs.Add(ToDib(bmp, s)); }
                }
            }

            using (var fs = new FileStream(icoPath, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((ushort)1); w.Write((ushort)32);
                    w.Write(blobs[i].Length); w.Write(offset);
                    offset += blobs[i].Length;
                }
                foreach (var b in blobs) w.Write(b);
            }

            using (var big = Scale(src, 512, cornerRatio)) big.Save(pngPath, ImageFormat.Png);
            using (var mark = Scale(src, markSize, cornerRatio)) mark.Save(markPngPath, ImageFormat.Png);
        }
        return icoPath + "  " + new FileInfo(icoPath).Length + " bytes";
    }
}
'@

Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing
[BrandIcon]::Build($SrcPng, $IcoOut, $PngOut, $MarkPngOut, $CornerRatio, $MarkSize)
