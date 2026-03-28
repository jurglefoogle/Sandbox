using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Terraform.Rendering;

/// <summary>
/// Reusable wireframe sphere used for hit and influence indicators.
/// Keeps the geometry out of Game1 so the interaction view can evolve independently.
/// </summary>
public sealed class WireframeSphere : IDisposable
{
    private readonly GraphicsDevice _graphicsDevice;
    private readonly BasicEffect _effect;
    private readonly Vector3[] _positions;
    private readonly VertexPositionColor[] _vertices;
    private readonly DynamicVertexBuffer _vertexBuffer;

    private Color _currentColor = Color.Transparent;

    public int VertexCount => _vertices.Length;

    public WireframeSphere(GraphicsDevice graphicsDevice, float radius, int rings = 12, int slices = 16)
    {
        _graphicsDevice = graphicsDevice;
        _effect = new BasicEffect(graphicsDevice)
        {
            VertexColorEnabled = true,
            LightingEnabled = false,
        };

        _positions = BuildPositions(radius, rings, slices);
        _vertices = new VertexPositionColor[_positions.Length];
        ApplyColor(Color.White);

        _vertexBuffer = new DynamicVertexBuffer(
            graphicsDevice,
            typeof(VertexPositionColor),
            VertexCount,
            BufferUsage.WriteOnly);

        _vertexBuffer.SetData(_vertices, 0, VertexCount, SetDataOptions.Discard);
    }

    public void Draw(Camera camera, Vector3 center, Color color)
    {
        if (VertexCount == 0)
            return;

        if (color != _currentColor)
        {
            ApplyColor(color);
            _vertexBuffer.SetData(_vertices, 0, VertexCount, SetDataOptions.Discard);
        }

        _effect.View = camera.View;
        _effect.Projection = camera.Projection;
        _effect.World = Matrix.CreateTranslation(center);

        _graphicsDevice.SetVertexBuffer(_vertexBuffer);
        _graphicsDevice.RasterizerState = RasterizerState.CullNone;
        _graphicsDevice.DepthStencilState = DepthStencilState.None;

        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _graphicsDevice.DrawPrimitives(PrimitiveType.LineList, 0, VertexCount / 2);
        }

        _graphicsDevice.DepthStencilState = DepthStencilState.Default;
    }

    private void ApplyColor(Color color)
    {
        for (int i = 0; i < _positions.Length; i++)
            _vertices[i] = new VertexPositionColor(_positions[i], color);

        _currentColor = color;
    }

    private static Vector3[] BuildPositions(float radius, int rings, int slices)
    {
        var positions = new List<Vector3>();

        for (int ring = 0; ring <= rings; ring++)
        {
            float theta = MathHelper.Pi * ring / rings;
            float sinTheta = MathF.Sin(theta);
            float cosTheta = MathF.Cos(theta);

            for (int slice = 0; slice < slices; slice++)
            {
                float phi0 = MathHelper.TwoPi * slice / slices;
                float phi1 = MathHelper.TwoPi * (slice + 1) / slices;

                positions.Add(new Vector3(
                    radius * sinTheta * MathF.Cos(phi0),
                    radius * cosTheta,
                    radius * sinTheta * MathF.Sin(phi0)));

                positions.Add(new Vector3(
                    radius * sinTheta * MathF.Cos(phi1),
                    radius * cosTheta,
                    radius * sinTheta * MathF.Sin(phi1)));
            }
        }

        for (int slice = 0; slice < slices; slice++)
        {
            float phi = MathHelper.TwoPi * slice / slices;

            for (int ring = 0; ring < rings; ring++)
            {
                float theta0 = MathHelper.Pi * ring / rings;
                float theta1 = MathHelper.Pi * (ring + 1) / rings;

                positions.Add(new Vector3(
                    radius * MathF.Sin(theta0) * MathF.Cos(phi),
                    radius * MathF.Cos(theta0),
                    radius * MathF.Sin(theta0) * MathF.Sin(phi)));

                positions.Add(new Vector3(
                    radius * MathF.Sin(theta1) * MathF.Cos(phi),
                    radius * MathF.Cos(theta1),
                    radius * MathF.Sin(theta1) * MathF.Sin(phi)));
            }
        }

        return positions.ToArray();
    }

    public void Dispose()
    {
        _vertexBuffer.Dispose();
        _effect.Dispose();
    }
}
