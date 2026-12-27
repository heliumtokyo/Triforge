// A stand-alone host for Triforge's true-color PPU extensions. No game data,
// memory image, launcher, or device APIs are involved.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using Triforge.Snes;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

public static partial class Browser
{
    const int W = 320, H = 224, Side = (W - 256) / 2;
    static readonly Ppu Chip = new();
    static readonly byte[] Frame = new byte[W * H * 4];
    static readonly Dictionary<int, Ppu.ExtImage> Pictures = new();
    static readonly Dictionary<int, Ppu.ExtBgTile[]> Tiles = new();
    static byte[] terrain;
    static int cols, rows;

    public static void Main() {}

    [JSExport]
    public static void Reset(int width, int height, byte[] flags)
    {
        if (width < 1 || height < 1 || width > 256 || height > 256 || flags.Length != width * height)
            throw new ArgumentException("Invalid map size");
        cols = width;
        rows = height;
        terrain = flags;
        Chip.Reset();
        Chip.extObjs.Clear();
        Chip.extBgTiles = [new(),new()];
        Chip.mode = 1;
        Chip.brightness = 15;
        Chip.forcedBlank = false;
        Chip.screenEnabled[0] = 0x13;
        Chip.extraLeftRight = Side;
        Chip.SetExtraSideSpace(Side, Side, 0);
    }

    [JSExport]
    public static void Image(int id, int w, int h, byte[] rgba)
    {
        if (w < 1 || h < 1 || w > 2048 || h > 2048 || rgba.Length != w * h * 4)
            throw new ArgumentException("Invalid RGBA sprite");
        ushort[] px = new ushort[w * h];
        for (int i = 0, j = 0; i < px.Length; i++, j += 4)
            if (rgba[j+3] >= 100)
                px[i] = (ushort)(0x8000 | (rgba[j] >> 3) | (rgba[j+1] >> 3) << 5 | (rgba[j+2] >> 3) << 10);
        Pictures[id] = new Ppu.ExtImage(w,h,px);
        Tiles.Remove(id);
    }

    // The world grid uses 16px tiles, each made up of four PPU characters.
    static Ppu.ExtBgTile[] Split(int id)
    {
        if (Tiles.TryGetValue(id, out var cached)) return cached;
        var img = Pictures[id];
        if (img.Width != 16 || img.Height != 16) throw new ArgumentException("Expected 16x16 tile");
        var parts = new Ppu.ExtBgTile[4];
        for (int n = 0; n < 4; n++)
        {
            var p = new ushort[64];
            for (int y = 0; y < 8; y++)
                Array.Copy(img.Pixels, ((n >> 1) * 8 + y) * 16 + (n & 1) * 8, p, y * 8, 8);
            parts[n] = new Ppu.ExtBgTile { Pixels = p };
        }
        return Tiles[id] = parts;
    }

    [JSExport]
    public static void Map(int layer, int[] ids)
    {
        if ((uint)layer > 1 || ids.Length != cols * rows) throw new ArgumentException("Invalid tile layer");
        var map = Chip.extBgTiles[layer];
        map.Clear();
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] < 0) continue;
            var parts = Split(ids[i]);
            for (int n = 0; n < 4; n++)
            {
                var t = parts[n];
                map[Ppu.ExtBgKey(i % cols * 2 + n % 2, i / cols * 2 + n / 2)] =
                    layer == 1 ? t : new Ppu.ExtBgTile { Pixels = t.Pixels, High = true };
            }
        }
    }

    [JSExport]
    public static bool CanWalk(int x, int y, int halfWidth, int halfHeight, int mask)
    {
        if (halfWidth < 0 || halfHeight < 0 || x < halfWidth || y < halfHeight ||
            x >= cols * 16 - halfWidth || y >= rows * 16 - halfHeight) return false;
        for (int j = (y - halfHeight) / 16; j <= (y + halfHeight) / 16; j++)
            for (int i = (x - halfWidth) / 16; i <= (x + halfWidth) / 16; i++)
                if ((terrain[j * cols + i] & mask) != 0) return false;
        return true;
    }

    // A draw list is a sequence of (picture, world x, world y, flags), front first.
    [JSExport]
    public static byte[] Render(int left, int top, int[] list)
    {
        if (list.Length % 4 != 0) throw new ArgumentException("Incomplete object");
        for (int n = 0; n < 2; n++)
        {
            Chip.bgLayer[n].hScroll = (ushort)(Chip.extBgWorldX[n] = left + Side);
            Chip.bgLayer[n].vScroll = (ushort)(Chip.extBgWorldY[n] = top - 1);
        }
        Chip.extObjs.Clear();
        for (int n = 0; n < list.Length; n += 4)
        {
            var pic = Pictures[list[n]];
            int flags = list[n+3];
            Chip.extObjs.Add(new Ppu.ExtObj {
                Image = pic, Width = pic.Width, Height = pic.Height,
                X = list[n+1] - left - Side, Y = list[n+2] - top, Priority = 2,
                HFlip = (flags & 1) != 0, Flash = (flags & 2) != 0, Top = (flags & 4) != 0
            });
        }
        Chip.BeginDrawing(Frame, W * 4, Ppu.kPpuRenderFlags_NewRenderer | Ppu.kPpuRenderFlags_NoSpriteLimits);
        for (int y = 1; y <= H; y++) Chip.RunLine(y);
        for (int i = 0; i < Frame.Length; i += 4)
        {
            (Frame[i], Frame[i+2]) = (Frame[i+2], Frame[i]);
            Frame[i+3] = 255;
        }
        return Frame;
    }
}
