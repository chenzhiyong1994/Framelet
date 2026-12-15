using System.Drawing.Drawing2D;

namespace Framelet;

internal static class PanelIcons
{
    public static Bitmap Create(string kind, int size = 24, Color? color = null)
    {
        var image = new Bitmap(size, size);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(size / 24F, size / 24F);
        using var p = new Pen(color ?? BrandTheme.Ink, 1.7F) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(color ?? BrandTheme.Ink);
        switch (kind)
        {
            case "rect":
                g.DrawLines(p, [new(3,9),new(3,3),new(9,3)]); g.DrawLines(p,[new(15,3),new(21,3),new(21,9)]);
                g.DrawLines(p,[new(21,15),new(21,21),new(15,21)]);g.DrawLines(p,[new(9,21),new(3,21),new(3,15)]);break;
            case "active":
                using (var frame = BrandTheme.Rounded(new Rectangle(2, 4, 20, 16), 2))
                    g.DrawPath(p, frame);
                g.DrawLine(p, 3, 9, 21, 9);
                g.FillEllipse(fill, 5, 5.7f, 1.7f, 1.7f);
                g.FillEllipse(fill, 8, 5.7f, 1.7f, 1.7f);
                break;
            case "window":
                g.DrawLines(p, [new(8, 18), new(3, 18), new(3, 4), new(19, 4), new(19, 9)]);
                g.DrawLine(p, 3, 8, 19, 8);
                using (var selection = new SolidBrush(BrandTheme.AccentPale))
                    g.FillRectangle(selection, 9, 11, 13, 10);
                using (var outline = new Pen(BrandTheme.AccentText, 2))
                    g.DrawRectangle(outline, 9, 11, 13, 10);
                break;
            case "full":
                g.DrawRectangle(p,2,3,20,15);g.DrawLine(p,12,18,12,22);g.DrawLine(p,7,22,17,22);break;
            case "scroll":
                g.DrawLines(p, [new(14, 21), new(3, 21), new(3, 3), new(14, 3)]);
                g.DrawLine(p, 7, 8, 13, 8);
                g.DrawLine(p, 7, 12, 11, 12);
                g.DrawLine(p, 18, 4, 18, 19);
                g.DrawLines(p, [new(14, 15), new(18, 19), new(22, 15)]);
                break;
            case "fixed":
                g.DrawRectangle(p, 3, 3, 18, 18);
                g.DrawLine(p, 8, 3, 8, 7);
                g.DrawLine(p, 13, 3, 13, 6);
                g.DrawLine(p, 3, 9, 6, 9);
                g.DrawLine(p, 3, 14, 7, 14);
                g.DrawLines(p, [new(12, 17), new(17, 17), new(17, 12)]);
                break;
            case "free":
                // A loop and a loose tail distinguish freehand capture from a fixed frame.
                g.DrawBezier(p, 7, 14, -5, 7, 15, -2, 21, 8);
                g.DrawBezier(p, 21, 8, 25, 15, 12, 19, 9, 15);
                g.DrawEllipse(p, 5, 13, 5, 5);
                g.DrawBezier(p, 7, 18, 6, 23, 14, 23, 13, 20);
                break;
            case "repeat":
                g.DrawArc(p, 4, 4, 16, 16, 0, 320);
                g.DrawLines(p, [new(13, 8), new(20, 8), new(20, 2)]);
                break;
            case "record":
                g.DrawRectangle(p,3,5,13,14);g.DrawPolygon(p,[new(16,10),new(22,7),new(22,17),new(16,14)]);g.FillEllipse(fill,7,9,5,5);break;
            case "editor":
                g.DrawRectangle(p,3,3,18,18);g.DrawLines(p,[new(5,17),new(10,11),new(14,15),new(17,12),new(21,17)]);g.DrawEllipse(p,14,6,3,3);break;
            case "open":
                g.DrawLines(p,[new(3,19),new(3,4),new(10,4),new(13,7),new(21,7),new(21,10)]);g.DrawPolygon(p,[new(3,19),new(6,10),new(23,10),new(20,19)]);break;
            case "clipboard":
                g.DrawRectangle(p,5,4,14,18);g.DrawRectangle(p,9,2,6,5);g.DrawLine(p,9,12,15,12);g.DrawLine(p,9,16,15,16);break;
            case "more":
                foreach (int x in new[] { 5, 12, 19 }) g.FillEllipse(fill, x - 2, 10, 4, 4);
                break;
            case "settings":
                g.DrawLine(p,4,6,20,6);g.DrawLine(p,4,12,20,12);g.DrawLine(p,4,18,20,18);g.FillEllipse(fill,7,3,6,6);g.FillEllipse(fill,14,9,6,6);g.FillEllipse(fill,5,15,6,6);break;
            case "ruler":
                g.DrawRectangle(p,2,6,20,12);for(int x=6;x<22;x+=4)g.DrawLine(p,x,6,x,x%8==2?13:10);break;
            case "color":
                g.DrawPolygon(p,[new(5,15),new(15,5),new(19,9),new(9,19),new(4,20)]);g.DrawLine(p,14,3,21,10);break;
            case "magnifier":
                g.DrawEllipse(p,3,3,13,13);g.DrawLine(p,15,15,22,22);g.DrawLine(p,9.5F,6,9.5F,13);g.DrawLine(p,6,9.5F,13,9.5F);break;
            default:
                g.DrawEllipse(p,5,5,14,14);g.DrawLine(p,12,1,12,7);g.DrawLine(p,12,17,12,23);g.DrawLine(p,1,12,7,12);g.DrawLine(p,17,12,23,12);break;
        }
        return image;
    }
}
