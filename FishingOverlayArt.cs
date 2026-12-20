using System;
using UnityEngine;

namespace BetterCompass;

internal static class FishingOverlayArt
{
    private const float Fill = 0.25f;
    private static float Unit(float v) => Math.Max(0, Math.Min(1, v));
    private static byte Byte(float v) => (byte)(Unit(v) * 255 + .5f);

    // Fold into one quadrant, then measure arc length along straight edges and quarter circle.
    internal static Color32[] Rectangle(int width, int height, bool hot)
    {
        var pixels = new Color32[width * height];
        float stroke = height * (hot ? .155f : .112f);
        float radius = height * .30f, a = width * .5f - radius, b = height * .5f - radius;
        float r = radius - stroke * .5f;
        float quarter = a + b + r * (float)Math.PI / 2;
        float pitch = quarter / Math.Max(2, (int)Math.Round(quarter / (.56f * height)));
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float u = Math.Abs(x + .5f - width / 2f) - a, v = Math.Abs(y + .5f - height / 2f) - b;
            float dx = Math.Max(0,u), dy = Math.Max(0,v);
            float d = (float)Math.Sqrt(dx*dx + dy*dy) + Math.Min(0,Math.Max(u,v)) - radius;
            float path = u <= 0 ? a + u : v <= 0 ? quarter - b - v : a + r * (float)Math.Atan2(u,v);
            float gap = Math.Max(0, Math.Abs(path - pitch * (float)Math.Round(path / pitch)) - pitch * .225f);
            float edge = d + stroke * .5f;
            float ink = Unit(.5f + stroke * .5f - (float)Math.Sqrt(edge*edge + gap*gap));
            float fill = (hot ? .38f : Fill) * Unit(.5f - d);
            pixels[y*width+x] = new Color32(255,255,255,Byte(fill + ink * ((hot ? 1f : .86f) - fill)));
        }
        return pixels;
    }

    // A light ground keeps black silhouettes readable on the dark inventory.
    internal static Color32[] Inset(int size)
    {
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float x = (i % size + .5f) * 2 / size - 1, y = (i / size + .5f) * 2 / size - 1;
            float radius = (float)Math.Sqrt(x*x + y*y);
            pixels[i] = new Color32(255,255,255,Byte(Unit((1-radius)*24) * (1-.32f*radius)));
        }
        return pixels;
    }

    // Alternating open and edge-on capsule links, with a dark cut and a silver bevel.
    internal static Color32[] Chains(int size)
    {
        var pixels = new Color32[size*size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x+.5f)/size-.5f, v = (y+.5f)/size-.5f;
            Color32 color = default;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                float along = .8f*u + dir*.6f*v, cross = .8f*v - dir*.6f*u;
                int link = (int)Math.Round(along/.121f);
                if (Math.Abs(link)>4) continue;
                float t = along - link*.121f;
                bool flat = (link & 1) != 0;
                float dx = Math.Max(0,Math.Abs(t)-(flat ? .048f : .032f));
                float dist = (float)Math.Sqrt(dx*dx+cross*cross);
                float d = flat ? dist : Math.Abs(dist-.047f);
                float alpha = Unit(.5f+(.026f-d)*size);
                if (alpha <= 0) continue;
                float light = Unit(.23f+.68f*Unit(1-d/.023f)+cross*3.2f);
                if (d > .016f) light = .065f;
                if (flat && Math.Abs(t) > .045f) light *= .45f;
                color = new Color32(Byte(light*.94f),Byte(light),Byte(light*1.09f),Byte(alpha));
            }
            pixels[y*size+x] = color;
        }
        return pixels;
    }

    internal static Color32[] Token(int size, bool bead)
    {
        var p = new Color32[size*size];
        for (int i=0; i<p.Length; i++)
        {
            float x=(i%size+.5f)/size-.5f, y=(i/size+.5f)/size-.5f;
            float r=(float)Math.Sqrt(x*x+y*y);
            float edge=bead ? .34f : .33f+.06f*(float)Math.Cos(7*Math.Atan2(x,y));
            if (r>edge || bead && r<.09f) continue;
            float value = r>edge-.03f ? .25f : Unit(.69f+y-.42f*x);
            p[i]=new Color32(Byte(value),Byte(value*.89f),Byte(value*.72f),255);
        }
        return p;
    }
}
