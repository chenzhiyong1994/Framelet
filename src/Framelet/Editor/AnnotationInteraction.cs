using System.Drawing.Drawing2D;

namespace Framelet;

internal sealed partial class ImageCanvas
{
    private int selectedMark = -1;
    private Action<bool>? finishText;

    internal EditorDocument.Mark? SelectedMark =>
        document != null && selectedMark >= 0 && selectedMark < document.Marks.Count ? document.Marks[selectedMark] : null;

    internal void Restyle(Color? color = null, float? width = null, float? size = null)
    {
        if (color.HasValue) StrokeColor = color.Value;
        if (width.HasValue) StrokeWidth = width.Value;
        if (size.HasValue) TextSize = size.Value;
        if (SelectedMark is { } mark)
            ReplaceSelected(mark with { Color = color ?? mark.Color, Width = width ?? mark.Width, FontSize = size ?? mark.FontSize });
        else SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReplaceSelected(EditorDocument.Mark? next)
    {
        var index = selectedMark;
        TryEdit(() =>
        {
            document?.ChangeMark(index, next);
            selectedMark = next == null ? -1 : index;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        });
    }

    private Point MarkOffset(EditorDocument.Mark mark)
    {
        var rect = mark.Bounds(document!.Image);
        return new Point(
            (int)Math.Clamp(Math.Round(end.X - start.X), Math.Min(0, -rect.Left), Math.Max(0, document.Image.Width - rect.Right)),
            (int)Math.Clamp(Math.Round(end.Y - start.Y), Math.Min(0, -rect.Top), Math.Max(0, document.Image.Height - rect.Bottom)));
    }

    private void DrawSelectedMark(Graphics graphics, PointF origin)
    {
        var mark = SelectedMark!;
        var offset = dragging ? MarkOffset(mark) : Point.Empty;
        var bounds = mark.Bounds(document!.Image);
        bounds.Offset(offset);
        var rect = new RectangleF(origin.X + bounds.X * zoom, origin.Y + bounds.Y * zoom, bounds.Width * zoom, bounds.Height * zoom);
        if (offset != Point.Empty)
        {
            var state = graphics.Save();
            graphics.TranslateTransform(origin.X + offset.X * zoom, origin.Y + offset.Y * zoom);
            graphics.ScaleTransform(zoom, zoom);
            mark.Draw(graphics);
            graphics.Restore(state);
        }
        using var outline = new Pen(BrandTheme.Accent, 1.5f) { DashStyle = DashStyle.Dash };
        graphics.DrawRectangle(Pens.White, rect);
        graphics.DrawRectangle(outline, rect);
    }

    internal void CommitText() => finishText?.Invoke(true);

    private void EditText(PointF point, int index = -1)
    {
        if (document == null) return;
        var existing = index >= 0 ? document.Marks[index] : null;
        var source = document;
        void Commit(string? text)
        {
            if (document != source || string.IsNullOrWhiteSpace(text)) return;
            if (existing != null)
            {
                if (index < source.Marks.Count && source.Marks[index] == existing)
                    ReplaceSelected(existing with { Text = text });
            }
            else TryEdit(() => source.Annotate(AnnotationTool.Text, point, point, StrokeColor, StrokeWidth, text, fontSize: TextSize));
        }
        if (RequestText != null && existing == null) { Commit(RequestText()); return; }
        CommitText();
        var font = new Font("Microsoft YaHei UI", Math.Clamp((existing?.FontSize ?? TextSize) * zoom, 14, 46), GraphicsUnit.Pixel);
        var input = new TextBox
        {
            Text = existing?.Text ?? "", Multiline = true, AcceptsReturn = true, WordWrap = false,
            ScrollBars = ScrollBars.Both, Font = font, BorderStyle = BorderStyle.FixedSingle,
            BackColor = BrandTheme.Surface, ForeColor = BrandTheme.Ink,
            Width = Math.Max(80, Math.Min(440, ClientSize.Width - 16)), Height = Math.Min(ClientSize.Height, font.Height * 3 + 26),
            AccessibleName = "标注文字，回车完成，Shift 加回车换行，Esc 取消"
        };
        var origin = ImageOrigin;
        input.Location = new Point(Math.Clamp((int)(point.X * zoom + origin.X), 0, Math.Max(0, ClientSize.Width - input.Width)),
            Math.Clamp((int)(point.Y * zoom + origin.Y), 0, Math.Max(0, ClientSize.Height - input.Height)));
        void Finish(bool apply)
        {
            if (finishText == null) return;
            finishText = null;
            string text = input.Text;
            input.Dispose();
            font.Dispose();
            if (apply && !Disposing) Commit(text);
        }
        finishText = Finish;
        input.PreviewKeyDown += (_, args) =>
        {
            if (args.KeyCode is Keys.Escape or Keys.Enter) args.IsInputKey = true;
        };
        input.KeyDown += (_, args) =>
        {
            if (args.KeyCode != Keys.Escape && (args.KeyCode != Keys.Enter || args.Shift)) return;
            args.SuppressKeyPress = true;
            Finish(args.KeyCode == Keys.Enter);
            Focus();
        };
        input.LostFocus += (_, _) => Finish(true);
        Controls.Add(input);
        input.SelectAll();
        input.Focus();
    }
}
