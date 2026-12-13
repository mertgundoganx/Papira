namespace Papira.Rendering;

/// <summary>
/// How far each corner of a box is rounded, across and down: CSS lets every corner have an ellipse of its
/// own, which is what <c>border-radius: 10px 20px / 5px</c> states. All values are in points.
/// </summary>
internal readonly record struct CornerRadii(
    float TopLeftX,
    float TopLeftY,
    float TopRightX,
    float TopRightY,
    float BottomRightX,
    float BottomRightY,
    float BottomLeftX,
    float BottomLeftY)
{
    public static CornerRadii Uniform(float radius) => new(radius, radius, radius, radius, radius, radius, radius, radius);

    public bool Any =>
        (TopLeftX > 0 && TopLeftY > 0) || (TopRightX > 0 && TopRightY > 0) ||
        (BottomRightX > 0 && BottomRightY > 0) || (BottomLeftX > 0 && BottomLeftY > 0);

    /// <summary>
    /// The radii held to a box of the given size. Where the corners of a side would together be longer
    /// than the side, CSS shrinks all of them by the same factor, so that a pill stays a pill.
    /// </summary>
    public CornerRadii Fit(float width, float height)
    {
        if (!Any)
            return default;

        var factor = 1f;
        factor = Limit(factor, width, TopLeftX + TopRightX);
        factor = Limit(factor, width, BottomLeftX + BottomRightX);
        factor = Limit(factor, height, TopLeftY + BottomLeftY);
        factor = Limit(factor, height, TopRightY + BottomRightY);
        var f = factor < 1 ? Scale(factor) : this;

        // A corner flat in one direction is not rounded at all.
        return new CornerRadii(
            Both(f.TopLeftX, f.TopLeftY), Both(f.TopLeftY, f.TopLeftX),
            Both(f.TopRightX, f.TopRightY), Both(f.TopRightY, f.TopRightX),
            Both(f.BottomRightX, f.BottomRightY), Both(f.BottomRightY, f.BottomRightX),
            Both(f.BottomLeftX, f.BottomLeftY), Both(f.BottomLeftY, f.BottomLeftX));

        static float Limit(float factor, float side, float sum) =>
            sum > side && sum > 0 ? Math.Min(factor, Math.Max(0, side) / sum) : factor;

        static float Both(float value, float other) => value > 0 && other > 0 ? value : 0;
    }

    public CornerRadii Scale(float factor) => new(
        TopLeftX * factor, TopLeftY * factor, TopRightX * factor, TopRightY * factor,
        BottomRightX * factor, BottomRightY * factor, BottomLeftX * factor, BottomLeftY * factor);

    /// <summary>
    /// The corners of the edge that lies the given distances inside this one: the inside of a border, or
    /// the edge of the padding. A corner rounded less than the border is wide is square on the inside.
    /// </summary>
    public CornerRadii Inset(float left, float top, float right, float bottom) => new(
        Math.Max(0, TopLeftX - left), Math.Max(0, TopLeftY - top),
        Math.Max(0, TopRightX - right), Math.Max(0, TopRightY - top),
        Math.Max(0, BottomRightX - right), Math.Max(0, BottomRightY - bottom),
        Math.Max(0, BottomLeftX - left), Math.Max(0, BottomLeftY - bottom));

    /// <summary>
    /// The corners of an edge the given distance outside this one, as an outline or the spread of a
    /// shadow draws them: a rounded corner grows with it, and a square one stays square.
    /// </summary>
    public CornerRadii Outset(float distance)
    {
        return new CornerRadii(
            Grow(TopLeftX), Grow(TopLeftY), Grow(TopRightX), Grow(TopRightY),
            Grow(BottomRightX), Grow(BottomRightY), Grow(BottomLeftX), Grow(BottomLeftY));

        float Grow(float radius) => radius > 0 ? Math.Max(0, radius + distance) : 0;
    }
}
