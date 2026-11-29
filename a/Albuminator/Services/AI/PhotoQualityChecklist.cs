namespace Albuminator.Services.AI;

public static class PhotoQualityChecklist
{
    public const string Criteria = """
        focus and depth of field; camera shake, subject movement and intentional motion rendering;
        exposure, shadow/highlight detail and contrast; light direction, softness, texture and atmosphere;
        color harmony, separation, casts and saturation; framing, cropping, horizons, perspective and
        accidental tangencies; composition patterns, visual balance, leading lines, negative space,
        symmetry and rhythm; whether portrait or landscape framing suits the subject, composition,
        visual flow, mood and photographic intent; foreground/background depth, layering, subject
        separation and visual hierarchy; timing of changing elements; distractions, clutter, peripheral
        brightness and obstructions; mood and photographic intent; relevant expressions, eyes, gestures,
        pose and interaction; visible red-eye, flare, ghosting, color fringing, moire, banding, compression,
        noise, sharpening halos, dust and vignetting.
        """;
}
