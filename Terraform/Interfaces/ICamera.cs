using Microsoft.Xna.Framework;

namespace Terraform.Interfaces;

/// <summary>
/// Read-only camera contract consumed by input and raycast systems.
/// Beta owns the implementation in Rendering.
/// </summary>
public interface ICamera
{
    Matrix ViewMatrix { get; }
    Matrix ProjectionMatrix { get; }
    Vector3 Position { get; }
    Vector3 Forward { get; }

    void ApplyOrbitDelta(float azimuthDelta, float elevationDelta);
    void ApplyZoomDelta(float delta);
    void ApplyPanDelta(Vector2 screenDelta);
    void Reset();
}
