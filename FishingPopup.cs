using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BetterCompass;

internal sealed class FishingPopup : IDisposable
{
    private sealed class Locked
    {
        internal RectTransform Icon;
        internal string Asset;
        internal Vector2 At;
    }

    internal readonly FishingSpot Spot;
    private readonly List<Locked> locks = new();
    private readonly RectTransform panel, bubble;
    private readonly Rect bounds;
    private readonly float scale;
    private readonly Font font;
    private static readonly Color Paper = new(.82f,.84f,.84f);
    private static readonly Color Ink = new(.065f,.078f,.11f,.98f);
    private static readonly Color Gold = new(.88f,.78f,.58f);

    internal FishingPopup(Transform root, Font font, FishingSpot spot, Rect anchor, Rect area, float requested)
    {
        Spot = spot;
        this.font = font;
        int count = spot.Catches.Count;
        var (columns, rows) = spot.PopupGrid();
        float w = columns*106+32, h = rows*99+61;
        scale = Mathf.Min(requested,(area.width-12)/w,(area.height-12)/h);
        var size = new Vector2(w,h)*scale;
        float x = Mathf.Clamp(anchor.center.x-size.x*.5f,area.xMin+6,area.xMax-size.x-6);
        float y = anchor.yMax+9;
        if (y+size.y > area.yMax-6) y = anchor.yMin-size.y-9;
        bounds = new Rect(x,Mathf.Clamp(y,area.yMin+6,area.yMax-size.y-6),size.x,size.y);
        panel = Node<RawImage>(root,"Fishing catches",bounds.center,new Vector2(w,h)).rectTransform;
        panel.anchorMin = panel.anchorMax = Vector2.zero;
        panel.anchoredPosition = bounds.center;
        panel.localScale = Vector3.one*scale;
        panel.GetComponent<RawImage>().color = Ink;
        panel.gameObject.AddComponent<Outline>().effectColor = Gold;
        float titleY = h*.5f-24;
        Label(panel,spot.Region,new Vector2(0,titleY),w-16,19,Gold);
        var rule = Node<RawImage>(panel,"Rule",new Vector2(0,titleY-19),new Vector2(w-32,1));
        rule.color = new Color(.84f,.76f,.62f,.58f);
        for (int i=0;i<count;i++)
        {
            var item = spot.Catches[i];
            var fish = item as FishInfo;
            bool seen = FishingCatalog.IsCatchObtained(spot,item);
            bool locked = fish != null && FishingCatalog.EvaluateAvailability(item.Asset,spot).IsLocked;
            int row = i/columns, n = Math.Min(columns,count-row*columns);
            Vector2 at = new((i%columns-(n-1)*.5f)*106,h*.5f-83-row*99);
            var icon = Node<RawImage>(panel,item.Asset,at,new Vector2(68,60));
            icon.color = seen ? new Color(.25f,.28f,.33f) : Paper;
            var art = FishingCatalog.CatchArt(item);
            var tint = seen ? Color.white : Color.black;
            if (art != null)
            {
                float k = 51/Mathf.Max(.001f,art.Bounds.size.x,art.Bounds.size.y);
                var mesh = Node<MapInk>(icon.transform,"Catch",Vector2.zero,Vector2.zero);
                mesh.Bind(art,Matrix4x4.TRS(-art.Bounds.center*k,Quaternion.identity,Vector3.one*k),tint);
            }
            else
            {
                bool bead = item.Asset.StartsWith("Rosary",StringComparison.Ordinal);
                var token = Node<RawImage>(icon.transform,"Token",Vector2.zero,Vector2.one*52);
                token.texture = FishingMapOverlay.Texture(bead ? 2 : 3,96,96,() => FishingOverlayArt.Token(96,bead));
                token.color = tint;
            }
            if (locked)
            {
                var chain = Node<RawImage>(icon.transform,"Chains",Vector2.zero,Vector2.one*72);
                chain.texture = FishingMapOverlay.Texture(1,192,192,() => FishingOverlayArt.Chains(192));
                locks.Add(new Locked { Icon=icon.rectTransform, Asset=item.Asset, At=at });
            }
            Label(panel,seen || fish == null ? item.Name : "???",at-Vector2.up*49,102,15,Color.white);
        }
        bubble = Node<RawImage>(panel,"Unlock",Vector2.zero,new Vector2(212,34)).rectTransform;
        bubble.GetComponent<RawImage>().color = Ink;
        bubble.gameObject.AddComponent<Outline>().effectColor = Gold;
        Label(bubble,"点击以跳转至解锁条件",Vector2.zero,210,17,Color.white);
        bubble.gameObject.SetActive(false);
    }

    private static T Node<T>(Transform parent,string name,Vector2 at,Vector2 size) where T: Graphic
    {
        var g = new GameObject(name,typeof(RectTransform)).AddComponent<T>();
        g.transform.SetParent(parent,false);
        g.raycastTarget = false;
        g.rectTransform.sizeDelta = size;
        g.rectTransform.anchoredPosition = at;
        return g;
    }

    private void Label(Transform parent,string name,Vector2 at,float width,int size,Color color)
    {
        var text = Node<Text>(parent,name,at,new Vector2(width,40));
        text.font = font;
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = color;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.text = name;
    }

    internal bool Update(Vector2 mouse,bool click,out string jump)
    {
        jump = null;
        var local = (mouse-bounds.center)/scale;
        bool show = false;
        foreach (var l in locks)
        {
            var delta = local-l.At;
            bool hover = Mathf.Abs(delta.x)<37 && Mathf.Abs(delta.y)<33;
            l.Icon.localScale = Vector3.Lerp(l.Icon.localScale,Vector3.one*(hover ? 1.16f : 1),
                1-Mathf.Exp(-20*Time.unscaledDeltaTime));
            if (!hover) continue;
            show = true;
            float limit = Mathf.Max(0,panel.sizeDelta.x*.5f-109);
            bubble.anchoredPosition = new Vector2(Mathf.Clamp(l.At.x,-limit,limit),l.At.y+55);
            if (click) jump = l.Asset;
        }
        bubble.gameObject.SetActive(show);
        return bounds.Contains(mouse);
    }

    public void Dispose() => Object.Destroy(panel.gameObject);
}
