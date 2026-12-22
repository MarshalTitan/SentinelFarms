using System.Text.Json;
using SentinelCore.Ipc;
namespace SentinelFarms;

// Project a fixed set of non-sensitive controls. Settings itself never enters the backup.
internal static class DisplayBackup
{
    internal static string Capture(Settings s) => JsonSerializer.Serialize(new {
        Schema=1, s.Theme, s.Opacity, s.Design.TextScale, s.Design.IconRail, s.Design.ReducedMotion
    });

    internal static bool Restore(Settings s,string json,bool apply)
    {
        if(!PreferencePart.Safe(json))return false;
        using var doc=JsonDocument.Parse(json);
        var o=doc.RootElement;
        if(o.EnumerateObject().Count()!=6 ||
            !o.TryGetProperty("Schema",out var version) || version.ValueKind!=JsonValueKind.Number ||
            !version.TryGetInt32(out var schema) || schema!=1 ||
            !o.TryGetProperty("Theme",out var style) || style.ValueKind!=JsonValueKind.Number ||
            !style.TryGetInt32(out var theme) || theme is <0 or >4 ||
            !o.TryGetProperty("Opacity",out var opacity) || opacity.ValueKind!=JsonValueKind.Number ||
            !opacity.TryGetSingle(out float alpha) || alpha is <.2f or >1f ||
            !o.TryGetProperty("TextScale",out var scale) || scale.ValueKind!=JsonValueKind.Number ||
            !scale.TryGetSingle(out float size) || size is <.85f or >1.35f ||
            !o.TryGetProperty("IconRail",out var rail) || rail.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !o.TryGetProperty("ReducedMotion",out var motion) || motion.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return false;
        if(!apply)return true;
        s.Theme=theme; s.Opacity=alpha; s.Design.TextScale=size;
        s.Design.IconRail=rail.GetBoolean(); s.Design.ReducedMotion=motion.GetBoolean();
        return true;
    }
}
