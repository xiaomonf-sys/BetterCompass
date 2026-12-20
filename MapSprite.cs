using UnityEngine;

namespace BetterCompass;

internal readonly struct MapSprite
{
    internal readonly Sprite Sprite;
    internal readonly Matrix4x4 Matrix;
    internal readonly Color Color;
    internal readonly int Pass, Layer, Order;
    internal readonly float Z;

    internal MapSprite(SpriteRenderer source, Sprite sprite, Color color, Matrix4x4 matrix, int pass)
    {
        Sprite = sprite;
        Color = color;
        Pass = pass;
        Layer = SortingLayer.GetLayerValueFromID(source.sortingLayerID);
        Order = source.sortingOrder;
        Z = matrix.m23;
        if (source.flipX) matrix.SetColumn(0, -matrix.GetColumn(0));
        if (source.flipY) matrix.SetColumn(1, -matrix.GetColumn(1));
        Matrix = matrix;
    }

    internal static int Compare(MapSprite left, MapSprite right)
    {
        int pass = left.Pass.CompareTo(right.Pass);
        if (pass != 0) return pass;
        int layer = left.Layer.CompareTo(right.Layer);
        if (layer != 0) return layer;
        int order = left.Order.CompareTo(right.Order);
        return order != 0 ? order : right.Z.CompareTo(left.Z);
    }

    // Work in the map's local space. This keeps artwork geometry stable when the game
    // pans or scales its original map, without multiplying and cancelling world matrices.
    internal static Matrix4x4 ToMap(Transform node, Transform root)
    {
        var matrix = Matrix4x4.identity;
        for (var t = node; t; t = t.parent)
        {
            if (t == root)
                return matrix;
            matrix = LocalMatrix(t) * matrix;
        }
        return node ? root.worldToLocalMatrix * node.localToWorldMatrix : root.worldToLocalMatrix;
    }

    internal static Matrix4x4 LocalMatrix(Transform t) =>
        Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
}
