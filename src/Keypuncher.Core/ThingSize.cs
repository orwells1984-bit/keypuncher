namespace Keypuncher.Core;

/// <summary>
/// How big a thing is drawn and where its body sits, in units of the screen's short side, so the toy can tell what a
/// finger landed on without asking the renderer. <c>SceneRenderer</c> draws with the same numbers.
/// </summary>
public static class ThingSize
{
    /// <summary>A recipe's size 1 is this share of the short side across the radius, before the art style scales it.</summary>
    public const double RadiusPerSize = 0.11;

    /// <summary>A shape-drawn plant's stem is this many body radii long; a plant drawn from a picture rests on the ground
    /// with its middle one radius up.</summary>
    public const double StemRadii = 1.6;

    /// <summary>A thing's resting body radius in short sides: the recipe's size scaled for the art style, kept between the
    /// smallest the child can make out and the biggest that still fits the screen.</summary>
    public static double BodyRadius(Recipe recipe, double scale, ArtStyle style) =>
        Math.Clamp(recipe.Body.Size * RadiusPerSize * scale * style.SizeScale, style.MinDiameter / 2, style.MaxDiameter / 2);

    /// <inheritdoc cref="BodyRadius(Recipe, double, ArtStyle)"/>
    public static double BodyRadius(Entity e, ArtStyle style) => e.Recipe is { } r ? BodyRadius(r, e.Scale, style) : 0;

    /// <summary>One short side in 0..1 screen units across and down, for a screen <paramref name="aspect"/> wide over high.</summary>
    public static (double X, double Y) ShortSide(double aspect) => aspect >= 1 ? (1 / aspect, 1) : (1, aspect);

    /// <summary>How far, in short sides, a finger at (<paramref name="x"/>, <paramref name="y"/>) is from a thing's drawn
    /// body: from its middle for a creature, and from the nearest point of the stretch a plant's head can be drawn on
    /// (one to <see cref="StemRadii"/> radii above where it meets the ground) for a plant, as the plant's head is drawn
    /// above its place.</summary>
    public static double DistanceToBody(Entity e, double x, double y, double aspect, ArtStyle style)
    {
        var (sx, sy) = ShortSide(aspect);
        var dx = (e.X - x) / sx;
        var bodyY = e.Y;
        if (e.Recipe?.Kind == RecipeKind.Plant)
        {
            var r = BodyRadius(e, style) * sy;
            bodyY = Math.Clamp(y, e.Y - (StemRadii * r), e.Y - r);
        }
        var dy = (bodyY - y) / sy;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
