using Microsoft.Xna.Framework;
using Terraform.Config;
using Terraform.Interfaces;

namespace Terraform.Rendering;

/// <summary>
/// Arcball orbit camera.
/// State: (azimuth°, elevation°, distance, pivot).
/// View and projection matrices are recomputed each frame from spherical coordinates.
/// No quaternion drift.
/// </summary>
public sealed class Camera : ICamera
{
    public float  Azimuth    { get; set; } = SimConfig.CameraDefaultAzim;
    public float  Elevation  { get; set; } = SimConfig.CameraDefaultElev;
    public float  Distance   { get; set; } = SimConfig.CameraDefaultDist;
    public Vector3 Pivot     { get; set; }

    public Matrix View       { get; private set; }
    public Matrix Projection { get; private set; }
    public Vector3 Position  { get; private set; }
    public Vector3 Forward   { get; private set; }

    public Matrix ViewMatrix => View;
    public Matrix ProjectionMatrix => Projection;

    private readonly GraphicsDeviceManager _graphics;

    public Camera(GraphicsDeviceManager graphics)
    {
        _graphics = graphics;

        // Default pivot at world centre.
        var wx = SimConfig.WorldVoxelsX;
        var wy = SimConfig.WorldVoxelsY;
        var wz = SimConfig.WorldVoxelsZ;
        Pivot = new Vector3(wx * 0.5f, wy * 0.5f, wz * 0.5f);
    }

    public void UpdateMatrices()
    {
        float azRad  = MathHelper.ToRadians(Azimuth);
        float elRad  = MathHelper.ToRadians(Elevation);

        // Spherical to Cartesian.
        float cosEl = (float)Math.Cos(elRad);
        Position = Pivot + Distance * new Vector3(
            cosEl * (float)Math.Sin(azRad),
            (float)Math.Sin(elRad),
            cosEl * (float)Math.Cos(azRad));

        View = Matrix.CreateLookAt(Position, Pivot, Vector3.Up);
        Forward = Vector3.Normalize(Pivot - Position);

        var vp = _graphics.GraphicsDevice.Viewport;
        float fov    = MathHelper.ToRadians(60f);
        float aspect = vp.Width / (float)vp.Height;
        Projection   = Matrix.CreatePerspectiveFieldOfView(fov, aspect, 0.5f, 1000f);
    }

    /// <summary>Orbit by screen-space pixel deltas.</summary>
    public void Orbit(float dxPixels, float dyPixels)
    {
        Azimuth   -= dxPixels * SimConfig.CameraOrbitSpeed;
        Elevation += dyPixels * SimConfig.CameraOrbitSpeed;
        Elevation  = Math.Clamp(Elevation, -89f, 89f);
    }

    /// <summary>Pan pivot in camera-right and camera-up XZ-projected directions.</summary>
    public void Pan(float dxPixels, float dyPixels)
    {
        float azRad = MathHelper.ToRadians(Azimuth);
        var right   = new Vector3((float)Math.Cos(azRad), 0, -(float)Math.Sin(azRad));
        var forward = new Vector3((float)Math.Sin(azRad), 0,  (float)Math.Cos(azRad));

        float speed = SimConfig.CameraPanSpeed * Distance * 0.01f;
        Pivot -= right   * dxPixels * speed;
        Pivot += forward * dyPixels * speed;
    }

    public void Zoom(float delta)
    {
        Distance -= delta * SimConfig.CameraZoomSpeed;
        Distance  = Math.Clamp(Distance, SimConfig.CameraMinDistance, SimConfig.CameraMaxDistance);
    }

    public void Reset()
    {
        Azimuth   = SimConfig.CameraDefaultAzim;
        Elevation = SimConfig.CameraDefaultElev;
        Distance  = SimConfig.CameraDefaultDist;
        var wx = SimConfig.WorldVoxelsX;
        var wy = SimConfig.WorldVoxelsY;
        var wz = SimConfig.WorldVoxelsZ;
        Pivot = new Vector3(wx * 0.5f, wy * 0.5f, wz * 0.5f);
    }

    public void ApplyOrbitDelta(float azimuthDelta, float elevationDelta) =>
        Orbit(azimuthDelta, elevationDelta);

    public void ApplyZoomDelta(float delta) =>
        Zoom(delta);

    public void ApplyPanDelta(Vector2 screenDelta) =>
        Pan(screenDelta.X, screenDelta.Y);

    /// <summary>Unprojects a screen position into a world-space ray.</summary>
    public Ray ScreenPointToRay(Microsoft.Xna.Framework.Point screenPos)
    {
        var vp = _graphics.GraphicsDevice.Viewport;
        var near = vp.Unproject(new Vector3(screenPos.X, screenPos.Y, 0f), Projection, View, Matrix.Identity);
        var far  = vp.Unproject(new Vector3(screenPos.X, screenPos.Y, 1f), Projection, View, Matrix.Identity);
        var dir  = Vector3.Normalize(far - near);
        return new Ray(Position, dir);
    }
}
