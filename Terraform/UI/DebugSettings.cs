namespace Terraform.UI;

/// <summary>
/// Shared toggle state for debug/overlay visibility.
/// Gamma sets these from input; Beta and DebugOverlay read them when drawing.
/// </summary>
public static class DebugSettings
{
    /// <summary>Toggled by F3. Controls the full debug overlay and chunk wireframes.</summary>
    public static bool ShowDebugOverlay { get; set; } = true;

    /// <summary>Toggled by F1. Controls the key-bindings legend in the corner.</summary>
    public static bool ShowControlsLegend { get; set; } = true;
}
