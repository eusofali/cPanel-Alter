using System.Collections.Immutable;

namespace SnapReel.Core;

/// <summary>A position in image pixels.</summary>
public readonly record struct PointD(double X, double Y);

public enum AnnotationKind { Arrow, Line, Rectangle, Ellipse, Pen, Text, Step, Highlight, Blur, Redact }

/// <summary>
/// One object drawn on a picture. A and B are the two ends or corners; a step number is centred on A;
/// text is centred between A and B, which hold its measured box.
/// </summary>
public sealed record Annotation(AnnotationKind Kind, PointD A, PointD B)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public uint Color { get; init; } = 0xFFE53935;
    public double Thickness { get; init; } = 4;
    public double FontSize { get; init; } = 24;
    public string Text { get; init; } = "";
    public int Number { get; init; }
    public ImmutableArray<PointD> Points { get; init; } = ImmutableArray<PointD>.Empty;

    public double Left => Math.Min(A.X, B.X);
    public double Top => Math.Min(A.Y, B.Y);
    public double Width => Math.Abs(B.X - A.X);
    public double Height => Math.Abs(B.Y - A.Y);
    public double StepRadius => FontSize * 0.85;

    /// <summary>True when the ends or corners can be dragged individually.</summary>
    public bool HasHandles => Kind is not (AnnotationKind.Pen or AnnotationKind.Text or AnnotationKind.Step);

    public Annotation Map(Func<PointD, PointD> map, double scale = 1) => this with
    {
        A = map(A),
        B = map(B),
        Points = Points.Select(map).ToImmutableArray(),
        Thickness = Thickness * scale,
        FontSize = FontSize * scale,
    };

    public Annotation Move(double dx, double dy) => Map(p => new(p.X + dx, p.Y + dy));

    public bool Hit(PointD p, double tolerance)
    {
        var reach = tolerance + Thickness / 2;
        switch (Kind)
        {
            case AnnotationKind.Arrow or AnnotationKind.Line:
                return Distance(p, A, B) <= reach;
            case AnnotationKind.Pen:
                if (Points.Length == 1) return Distance(p, Points[0], Points[0]) <= reach;
                for (var i = 1; i < Points.Length; i++)
                    if (Distance(p, Points[i - 1], Points[i]) <= reach) return true;
                return false;
            case AnnotationKind.Step:
                return Distance(p, A, A) <= StepRadius + tolerance;
            case AnnotationKind.Rectangle:
                return Inside(p, reach) && !Inside(p, -reach); // the outline only, so the content stays clickable
            case AnnotationKind.Ellipse:
                double rx = Width / 2, ry = Height / 2;
                if (rx < 1 || ry < 1) return Inside(p, reach);
                var d = Math.Sqrt(Math.Pow((p.X - Left - rx) / rx, 2) + Math.Pow((p.Y - Top - ry) / ry, 2));
                return Math.Abs(d - 1) * Math.Min(rx, ry) <= reach;
            default:
                return Inside(p, tolerance);
        }
    }

    private bool Inside(PointD p, double grow) =>
        p.X >= Left - grow && p.X <= Left + Width + grow && p.Y >= Top - grow && p.Y <= Top + Height + grow;

    private static double Distance(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        var t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        return Math.Sqrt(Math.Pow(p.X - a.X - t * dx, 2) + Math.Pow(p.Y - a.Y - t * dy, 2));
    }

    public static int NextStep(IEnumerable<Annotation> items) =>
        items.Where(a => a.Kind == AnnotationKind.Step).Select(a => a.Number).DefaultIfEmpty(0).Max() + 1;
}
