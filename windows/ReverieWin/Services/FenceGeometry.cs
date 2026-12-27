namespace ReverieWin.Services;

/// <summary>
/// 移植自原版 Screen/FenceGeometry.swift 与 Screen/DockEdgeGuard.swift 的几何判断（纯逻辑，无 Win32）。
/// 坐标均为屏幕物理像素，原点在主屏左上角，y 向下（与 CoreGraphics 全局坐标同向）。
/// </summary>
public static class FenceGeometry
{
    public readonly record struct P(double X, double Y);

    /// <summary>显示器/副屏矩形（左、上、宽、高）。</summary>
    public readonly record struct R(double Left, double Top, double Width, double Height)
    {
        public double MinX => Left;
        public double MinY => Top;
        public double MaxX => Left + Width;
        public double MaxY => Top + Height;

        /// <summary>原版 CGRect.contains：最小边算在内，最大边不算（半开区间）。</summary>
        public bool Contains(P p) => p.X >= Left && p.X < Left + Width && p.Y >= Top && p.Y < Top + Height;

        public bool Intersects(R o) =>
            Left < o.Left + o.Width && o.Left < Left + Width &&
            Top < o.Top + o.Height && o.Top < Top + Height;

        public static R From(PanelMonitor m) => new(m.Left, m.Top, m.Width, m.Height);
    }

    /// <summary>
    /// 原版 FenceGeometry.redirect：新位置落在副屏里就返回一个挡在副屏外面的位置；不在副屏里返回 null（放行）。
    /// 候选是副屏四条边外侧最近的点，取离「上一次位置」最近的一个，且该点必须真的落在另一块屏上。
    /// </summary>
    public static P? Redirect(P p, R fence, P last, Func<P, bool> onOtherScreen)
    {
        if (!fence.Contains(p)) return null;
        P[] candidates =
        {
            new(fence.MinX - 1, p.Y),
            new(fence.MaxX, p.Y),
            new(p.X, fence.MinY - 1),
            new(p.X, fence.MaxY),
        };
        var best = last; // 原版：候选都不可用时返回上一次的位置
        double bestD = double.MaxValue;
        foreach (var c in candidates)
        {
            if (fence.Contains(c) || !onOtherScreen(c)) continue;
            double dx = c.X - last.X, dy = c.Y - last.Y;
            double d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = c; }
        }
        return best;
    }

    public enum Edge { Left, Top, Right, Bottom }

    /// <summary>
    /// 原版 DockEdgeGuard.freeDockEdge：任务栏所在边在副屏上是否「空着」——把该边外侧 2px 的细条拿去跟
    /// 其它显示器比，有重叠说明那边还有一块屏，不保护；否则返回该边。
    /// </summary>
    public static Edge? FreeDockEdge(R target, Edge dockEdge, IEnumerable<R> allScreens)
    {
        R probe = dockEdge switch
        {
            Edge.Bottom => new(target.MinX, target.MaxY, target.Width, 2),
            Edge.Left => new(target.MinX - 2, target.MinY, 2, target.Height),
            Edge.Right => new(target.MaxX, target.MinY, 2, target.Height),
            Edge.Top => new(target.MinX, target.MinY - 2, target.Width, 2),
            _ => default,
        };
        foreach (var b in allScreens)
        {
            if (b == target) continue;
            if (b.Intersects(probe)) return null;
        }
        return dockEdge;
    }

    /// <summary>
    /// 原版 DockEdgeGuard.push：光标进了该边 6px 的条带就把它推回 16px 处；不在条带里返回 null。
    /// </summary>
    public static P? DockPush(P p, R t, Edge edge)
    {
        const double Band = 6, Margin = 16;
        var q = p;
        switch (edge)
        {
            case Edge.Bottom:
                if (p.Y >= t.MaxY - Band) q = new P(p.X, Math.Min(p.Y, t.MaxY - Margin));
                break;
            case Edge.Left:
                if (p.X <= t.MinX + Band) q = new P(Math.Max(p.X, t.MinX + Margin), p.Y);
                break;
            case Edge.Right:
                if (p.X >= t.MaxX - Band) q = new P(Math.Min(p.X, t.MaxX - Margin), p.Y);
                break;
            case Edge.Top:
                if (p.Y <= t.MinY + Band) q = new P(p.X, Math.Max(p.Y, t.MinY + Margin));
                break;
        }
        return q == p ? null : q;
    }
}
