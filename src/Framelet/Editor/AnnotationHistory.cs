using System.Drawing.Drawing2D;

namespace Framelet;

public sealed partial class EditorDocument
{
    // Raster operations start a new base image. All annotation revisions on a base share its
    // pixels. Only the current display bitmap is composited, so copy and save always agree.
    internal sealed record Mark(AnnotationTool Tool, PointF Start, PointF End, Color Color, float Width,
        string? Text, PointF[]? Points, int Number, float FontSize)
    {
        public void Draw(Graphics graphics) =>
            RenderAnnotation(graphics, Tool, Start, End, Color, Width, Text, Points, Number, FontSize);

        public Mark Translate(float dx, float dy)
        {
            PointF Move(PointF point) => new(point.X + dx, point.Y + dy);
            return this with { Start = Move(Start), End = Move(End), Points = Points?.Select(Move).ToArray() };
        }

        public RectangleF Bounds(Bitmap image)
        {
            RectangleF bounds = Normalized(Start, End);
            if (Tool == AnnotationTool.Text)
            {
                using var g = Graphics.FromImage(image);
                using var font = new Font("Microsoft YaHei UI", FontSize, GraphicsUnit.Pixel);
                bounds = new(Start, g.MeasureString(Text, font));
            }
            if (Tool == AnnotationTool.Number)
            {
                var radius = Math.Max(12, FontSize * .75f);
                bounds = new(Start.X - radius, Start.Y - radius, radius * 2, radius * 2);
            }
            if (Tool == AnnotationTool.Pen && Points is { Length: > 0 })
                bounds = RectangleF.FromLTRB(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X), Points.Max(p => p.Y));
            float padding = Tool == AnnotationTool.Arrow ? Width * 2 : Width / 2;
            bounds.Inflate(padding + 2, padding + 2);
            return bounds;
        }

        public bool Hit(Bitmap image, PointF point, float tolerance)
        {
            var bounds = Bounds(image);
            bounds.Inflate(tolerance, tolerance);
            if (!bounds.Contains(point)) return false;
            using var pen = new Pen(Color.Black, Width + tolerance * 2);
            using var path = new GraphicsPath();
            switch (Tool)
            {
                case AnnotationTool.Line:
                case AnnotationTool.Arrow:
                    path.AddLine(Start, End);
                    break;
                case AnnotationTool.Pen when Points?.Length > 1:
                    path.AddLines(Points);
                    break;
                case AnnotationTool.Rectangle:
                    path.AddRectangle(Normalized(Start, End));
                    break;
                case AnnotationTool.Ellipse:
                    path.AddEllipse(Normalized(Start, End));
                    break;
                default: return true;
            }
            return path.IsOutlineVisible(point, pen);
        }
    }

    internal IReadOnlyList<Mark> Marks => current.Marks;

    internal int HitMark(PointF point, float tolerance) =>
        Array.FindLastIndex(current.Marks, mark => mark.Hit(Image, point, tolerance));

    internal void ChangeMark(int index, Mark? replacement)
    {
        if (index < 0 || index >= current.Marks.Length) return;
        var marks = current.Marks.ToList();
        if (replacement == null) marks.RemoveAt(index);
        else if (marks[index] == replacement) return;
        else marks[index] = replacement;
        CommitMarks(marks.ToArray());
    }

    private void CommitMarks(Mark[] marks) => Commit(new Revision(current.Source, marks, ++nextRevision));
    private void Commit(Bitmap next) => Commit(new Revision(next, [], ++nextRevision));

    private void Commit(Revision next)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var previous = current;
        Display(next);
        undo.Add(previous);
        var discarded = redo.Select(rev => rev.Source).ToHashSet();
        redo.Clear();
        var retained = new HashSet<Bitmap> { current.Source };
        long bytes = 0;
        for (int i = undo.Count - 1; i >= 0; i--)
        {
            var bitmap = undo[i].Source;
            long extra = retained.Contains(bitmap) ? 0 : (long)bitmap.Width * bitmap.Height * 4;
            if (i != undo.Count - 1 && (undo.Count - i > 30 || bytes + extra > 256L * 1024 * 1024))
            {
                discarded.UnionWith(undo.Take(i + 1).Select(rev => rev.Source));
                undo.RemoveRange(0, i + 1);
                break;
            }
            retained.Add(bitmap);
            bytes += extra;
        }
        discarded.ExceptWith(retained);
        foreach (var bitmap in discarded) bitmap.Dispose();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Navigate(List<Revision> from, List<Revision> to)
    {
        if (from.Count == 0) return;
        var previous = current;
        Display(from[^1]);
        from.RemoveAt(from.Count - 1);
        to.Add(previous);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Display(Revision next)
    {
        Bitmap display = next.Source;
        if (next.Marks.Length > 0)
        {
            if (current.Source == next.Source && Image != current.Source)
            {
                display = Image;
                // Appending a stroke needs no image copy. For edits and undo restore the old
                // affected pixels and replay the intersecting marks in their original order.
                bool append = next.Marks.Length == current.Marks.Length + 1 &&
                    next.Marks.AsSpan(0, current.Marks.Length).SequenceEqual(current.Marks);
                if (append)
                {
                    using var g = Graphics.FromImage(display);
                    next.Marks[^1].Draw(g);
                }
                else
                {
                    var changed = new HashSet<Mark>(current.Marks, ReferenceEqualityComparer.Instance);
                    changed.SymmetricExceptWith(next.Marks);
                    var area = Rectangle.Empty;
                    foreach (var mark in changed)
                    {
                        var bounds = Rectangle.Ceiling(mark.Bounds(next.Source));
                        // AdjustableArrowCap extends five line widths, even on very short lines.
                        int bleed = mark.Tool == AnnotationTool.Arrow ? (int)(mark.Width * 5 + 4) : 4;
                        bounds.Inflate(bleed, bleed);
                        area = area.IsEmpty ? bounds : Rectangle.Union(area, bounds);
                    }
                    area.Intersect(new Rectangle(Point.Empty, display.Size));
                    if (!area.IsEmpty)
                    {
                        using var g = Graphics.FromImage(display);
                        g.SetClip(area);
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.DrawImage(next.Source, area, area, GraphicsUnit.Pixel);
                        g.CompositingMode = CompositingMode.SourceOver;
                        foreach (var mark in next.Marks) mark.Draw(g);
                    }
                }
            }
            else
            {
                display = Copy(next.Source);
                try
                {
                    using var g = Graphics.FromImage(display);
                    foreach (var mark in next.Marks) mark.Draw(g);
                }
                catch { display.Dispose(); throw; }
            }
        }
        if (Image != display && Image != current.Source) Image.Dispose();
        current = next;
        Image = display;
    }
}
