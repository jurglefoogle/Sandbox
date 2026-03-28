using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Runtime.InteropServices;

namespace Terraform.Rendering;

/// <summary>
/// Vertex with position, color, and normal — used by the Marching Cubes mesh pipeline.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct VertexPositionColorNormal : IVertexType
{
    public Vector3 Position;
    public Color   Color;
    public Vector3 Normal;

    public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration(
        new VertexElement(0,  VertexElementFormat.Vector3, VertexElementUsage.Position,     0),
        new VertexElement(12, VertexElementFormat.Color,   VertexElementUsage.Color,        0),
        new VertexElement(16, VertexElementFormat.Vector3, VertexElementUsage.Normal,       0));

    VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;

    public VertexPositionColorNormal(Vector3 position, Color color, Vector3 normal)
    {
        Position = position;
        Color    = color;
        Normal   = normal;
    }
}
