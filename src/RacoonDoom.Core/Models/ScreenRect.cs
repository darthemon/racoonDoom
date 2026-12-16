namespace RacoonDoom.Core.Models;

/// <summary>
/// 물리 화면 픽셀 좌표 기준 사각형.
/// </summary>
public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double Area => Math.Max(0, Width) * Math.Max(0, Height);
    public double CenterX => Left + (Width / 2.0);
    public double CenterY => Top + (Height / 2.0);
    public bool IsEmpty => Width <= 0 || Height <= 0 || double.IsNaN(Left) || double.IsNaN(Top) || double.IsNaN(Width) || double.IsNaN(Height);

    public static ScreenRect FromBounds(double left, double top, double right, double bottom)
        => new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

    public ScreenRect Inflate(double dx, double dy)
        => new(Left - dx, Top - dy, Math.Max(0, Width + (dx * 2.0)), Math.Max(0, Height + (dy * 2.0)));

    public bool Intersects(ScreenRect other)
        => !IsEmpty && !other.IsEmpty
           && Left < other.Right
           && Right > other.Left
           && Top < other.Bottom
           && Bottom > other.Top;

    public double IntersectionArea(ScreenRect other)
    {
        if (!Intersects(other))
        {
            return 0;
        }

        double xOverlap = Math.Min(Right, other.Right) - Math.Max(Left, other.Left);
        double yOverlap = Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top);
        return Math.Max(0, xOverlap) * Math.Max(0, yOverlap);
    }

    public ScreenRect Union(ScreenRect other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;

        return FromBounds(
            Math.Min(Left, other.Left),
            Math.Min(Top, other.Top),
            Math.Max(Right, other.Right),
            Math.Max(Bottom, other.Bottom));
    }

    public double IoU(ScreenRect other)
    {
        double inter = IntersectionArea(other);
        if (inter <= 0) return 0;

        double union = Area + other.Area - inter;
        return union > 0 ? inter / union : 0;
    }

    public ScreenRect ClampTo(ScreenRect bounds)
    {
        if (IsEmpty || bounds.IsEmpty)
        {
            return default;
        }

        double l = Math.Max(Left, bounds.Left);
        double t = Math.Max(Top, bounds.Top);
        double r = Math.Min(Right, bounds.Right);
        double b = Math.Min(Bottom, bounds.Bottom);
        return FromBounds(l, t, r, b);
    }
}
