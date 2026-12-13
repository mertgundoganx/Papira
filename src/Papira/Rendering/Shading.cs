using Papira.Infrastructure;

namespace Papira.Rendering;

/// <summary>
/// One colour of a gradient. <paramref name="Alpha"/> is the transparency of that stop, which PDF cannot
/// express in a shading and which the renderer therefore turns into a soft mask. <paramref name="Exponent"/>
/// bends the way to the next stop: 1 is a straight blend, and a CSS colour hint moves the halfway point
/// with an exponent of its own.
/// </summary>
internal readonly record struct ColorStop(float Offset, Color Color, float Alpha = 1, float Exponent = 1);

/// <summary>
/// A linear or radial gradient. Coordinates are in the layout space of the element being filled
/// (origin at its top-left corner); <see cref="Matrix"/> places that space on the page.
/// </summary>
internal sealed record Shading(bool Radial, float X0, float Y0, float Radius0, float X1, float Y1, float Radius1, ColorStop[] Stops)
{
    public Matrix Matrix { get; init; } = Matrix.Identity;

    /// <summary>True when some of the gradient is transparent, which needs a mask beside the colours.</summary>
    public bool HasAlpha => Array.Exists(Stops, stop => stop.Alpha < 1);
}

/// <summary>A corner of a triangle of a mesh, with the colour the triangle has there.</summary>
internal readonly record struct MeshVertex(float X, float Y, Color Color, float Alpha);

/// <summary>A triangle of a mesh, whose colour blends smoothly between its three corners.</summary>
internal readonly record struct MeshTriangle(MeshVertex A, MeshVertex B, MeshVertex C);

/// <summary>
/// A shading made of triangles, each blending between the colours of its corners. It draws what PDF has
/// no shading of its own for, such as a conic gradient. Coordinates are in the layout space of the
/// element being filled; <see cref="Matrix"/> places that space on the page.
/// </summary>
internal sealed record MeshShading(MeshTriangle[] Triangles)
{
    public Matrix Matrix { get; init; } = Matrix.Identity;

    public bool HasAlpha => Array.Exists(Triangles, t => t.A.Alpha < 1 || t.B.Alpha < 1 || t.C.Alpha < 1);
}
