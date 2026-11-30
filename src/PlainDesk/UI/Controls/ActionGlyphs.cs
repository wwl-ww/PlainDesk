using System.Drawing.Drawing2D;

namespace PlainDesk;

internal enum ActionIcon
{
    Add, Sort, Check, Cancel, Edit, Up, Down, Top, Read, Copy, Search, More, Star,
    Code, Link, Window, Note, Checkbox, CheckboxChecked, Bulb, Trash, Paperclip, Palette, Swatch, Bold, Terminal, Folder,
    EntryFolder, EntryFolderOpen, Settings, Left, Right, Image
}

internal static class ActionGlyphs
{
    public static void Draw(Graphics graphics, ActionIcon icon, Point origin, int size, Color color)
    {
        GraphicsState state = graphics.Save();
        graphics.TranslateTransform(origin.X, origin.Y);
        graphics.ScaleTransform(size / 16f, size / 16f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.65f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        switch (icon)
        {
            case ActionIcon.Add:
                graphics.DrawLine(pen, 3, 8, 13, 8);
                graphics.DrawLine(pen, 8, 3, 8, 13);
                break;
            case ActionIcon.Image:
                graphics.DrawRectangle(pen, 2, 3, 12, 10);
                graphics.DrawEllipse(pen, 9.5f, 5, 1.5f, 1.5f);
                graphics.DrawLines(pen, new PointF[] { new(2, 11), new(6, 7.5f), new(8.5f, 10), new(10.5f, 8.5f), new(14, 12) });
                break;
            case ActionIcon.Settings:
                graphics.DrawPolygon(pen, new PointF[]
                {
                    new(6, 2), new(10, 2), new(10.6f, 4.2f), new(13, 4.2f), new(14.6f, 7),
                    new(13, 8.8f), new(13.8f, 11), new(11.2f, 13.4f), new(9, 12.7f),
                    new(7, 14), new(4.1f, 12.7f), new(4, 10.3f), new(2, 9), new(2.2f, 5.8f), new(4.5f, 5)
                });
                graphics.DrawEllipse(pen, 6.1f, 6.1f, 3.8f, 3.8f);
                break;
            case ActionIcon.Left:
                graphics.DrawLine(pen, 13, 8, 3, 8);
                graphics.DrawLines(pen, new Point[] { new(7, 4), new(3, 8), new(7, 12) });
                break;
            case ActionIcon.Right:
                graphics.DrawLine(pen, 3, 8, 13, 8);
                graphics.DrawLines(pen, new Point[] { new(9, 4), new(13, 8), new(9, 12) });
                break;
            case ActionIcon.Sort:
                graphics.DrawLine(pen, 2, 4, 9, 4);
                graphics.DrawLine(pen, 2, 8, 7, 8);
                graphics.DrawLine(pen, 2, 12, 5, 12);
                graphics.DrawLine(pen, 12, 5, 12, 13);
                graphics.DrawLines(pen, new Point[] { new(10, 11), new(12, 13), new(14, 11) });
                break;
            case ActionIcon.Check:
                graphics.DrawLines(pen, new Point[] { new(3, 8), new(6, 11), new(13, 4) });
                break;
            case ActionIcon.Cancel:
                graphics.DrawLine(pen, 4, 4, 12, 12);
                graphics.DrawLine(pen, 4, 12, 12, 4);
                break;
            case ActionIcon.Palette:
                graphics.DrawEllipse(pen, 2, 2, 12, 12);
                using (var paint = new SolidBrush(color))
                {
                    graphics.FillEllipse(paint, 4, 6, 2, 2);
                    graphics.FillEllipse(paint, 7, 4, 2, 2);
                    graphics.FillEllipse(paint, 10, 6, 2, 2);
                }
                graphics.DrawLine(pen, 8, 11, 10, 11);
                break;
            case ActionIcon.Swatch:
                using (var paint = new SolidBrush(color))
                    graphics.FillEllipse(paint, 3, 3, 10, 10);
                break;
            case ActionIcon.Bold:
                using (var letter = new GraphicsPath())
                {
                    letter.AddLine(4, 13, 4, 3);
                    letter.AddLine(4, 3, 8, 3);
                    letter.AddBezier(8, 3, 12, 3, 12, 8, 8, 8);
                    letter.AddLine(8, 8, 4, 8);
                    letter.StartFigure();
                    letter.AddLine(4, 8, 9, 8);
                    letter.AddBezier(9, 8, 13, 8, 13, 13, 9, 13);
                    letter.AddLine(9, 13, 4, 13);
                    graphics.DrawPath(pen, letter);
                }
                break;
            case ActionIcon.Trash:
                graphics.DrawLine(pen, 2.5f, 4.5f, 13.5f, 4.5f);
                graphics.DrawLines(pen, new PointF[] { new(6, 4.5f), new(6, 2), new(10, 2), new(10, 4.5f) });
                graphics.DrawLines(pen, new PointF[] { new(4, 4.5f), new(5, 14), new(11, 14), new(12, 4.5f) });
                graphics.DrawLine(pen, 8, 7, 8, 11.5f);
                break;
            case ActionIcon.Edit:
                graphics.DrawPolygon(pen, new Point[] { new(3, 13), new(4, 9), new(11, 2), new(14, 5), new(7, 12) });
                graphics.DrawLine(pen, 9, 4, 12, 7);
                break;
            case ActionIcon.Up:
                graphics.DrawLine(pen, 8, 3, 8, 13);
                graphics.DrawLines(pen, new Point[] { new(4, 7), new(8, 3), new(12, 7) });
                break;
            case ActionIcon.Down:
                graphics.DrawLine(pen, 8, 3, 8, 13);
                graphics.DrawLines(pen, new Point[] { new(4, 9), new(8, 13), new(12, 9) });
                break;
            case ActionIcon.Top:
                graphics.DrawLine(pen, 4, 2, 12, 2);
                graphics.DrawLine(pen, 8, 6, 8, 14);
                graphics.DrawLines(pen, new Point[] { new(4, 10), new(8, 6), new(12, 10) });
                break;
            case ActionIcon.Read:
                graphics.DrawRectangle(pen, 3, 2, 10, 12);
                graphics.DrawLine(pen, 6, 6, 10, 6);
                graphics.DrawLine(pen, 6, 10, 10, 10);
                break;
            case ActionIcon.Copy:
                graphics.DrawRectangle(pen, 6, 6, 8, 8);
                graphics.DrawLines(pen, new Point[] { new(3, 10), new(3, 3), new(10, 3) });
                break;
            case ActionIcon.Search:
                graphics.DrawEllipse(pen, 2, 2, 8.5f, 8.5f);
                graphics.DrawLine(pen, 9.4f, 9.4f, 14, 14);
                break;
            case ActionIcon.More:
                using (var dot = new SolidBrush(color))
                {
                    graphics.FillEllipse(dot, 2, 6.8f, 2.4f, 2.4f);
                    graphics.FillEllipse(dot, 6.8f, 6.8f, 2.4f, 2.4f);
                    graphics.FillEllipse(dot, 11.6f, 6.8f, 2.4f, 2.4f);
                }
                break;
            case ActionIcon.Star:
                graphics.DrawPolygon(pen, new PointF[]
                {
                    new(8, 1.5f), new(10, 5.7f), new(14.5f, 6.3f), new(11.2f, 9.5f), new(12, 14),
                    new(8, 11.9f), new(4, 14), new(4.8f, 9.5f), new(1.5f, 6.3f), new(6, 5.7f)
                });
                break;
            case ActionIcon.Code:
                graphics.DrawLines(pen, new PointF[] { new(5, 4.5f), new(2, 8), new(5, 11.5f) });
                graphics.DrawLine(pen, 9.3f, 3.5f, 6.7f, 12.5f);
                graphics.DrawLines(pen, new PointF[] { new(11, 4.5f), new(14, 8), new(11, 11.5f) });
                break;
            case ActionIcon.Terminal:
                graphics.DrawRectangle(pen, 1.5f, 2.5f, 13, 11);
                graphics.DrawLines(pen, new PointF[] { new(4, 5.5f), new(6.5f, 8), new(4, 10.5f) });
                graphics.DrawLine(pen, 8.5f, 10.5f, 11.5f, 10.5f);
                break;
            case ActionIcon.Link:
                graphics.TranslateTransform(8, 8);
                graphics.RotateTransform(-35);
                graphics.TranslateTransform(-8, -8);
                using (var links = new GraphicsPath())
                {
                    links.AddLine(6.2f, 11, 4.5f, 11);
                    links.AddArc(1.5f, 5, 6, 6, 90, 180);
                    links.AddLine(4.5f, 5, 6.2f, 5);
                    links.StartFigure();
                    links.AddLine(9.8f, 5, 11.5f, 5);
                    links.AddArc(8.5f, 5, 6, 6, -90, 180);
                    links.AddLine(11.5f, 11, 9.8f, 11);
                    graphics.DrawPath(pen, links);
                }
                graphics.DrawLine(pen, 5.5f, 8, 10.5f, 8);
                break;
            case ActionIcon.Window:
                graphics.DrawRectangle(pen, 2, 3, 12, 10);
                graphics.DrawLine(pen, 2, 6.5f, 14, 6.5f);
                break;
            case ActionIcon.Folder:
                graphics.DrawPolygon(pen, new PointF[] { new(1.5f, 3.5f), new(6, 3.5f), new(8, 5.5f),
                    new(14.5f, 5.5f), new(14.5f, 12.5f), new(1.5f, 12.5f) });
                break;
            case ActionIcon.EntryFolder:
            case ActionIcon.EntryFolderOpen:
                graphics.DrawPolygon(pen, new PointF[] { new(1.5f, 2.5f), new(6, 2.5f), new(8, 4.5f),
                    new(14.5f, 4.5f), new(14.5f, 13.5f), new(1.5f, 13.5f) });
                graphics.DrawLines(pen, icon == ActionIcon.EntryFolderOpen
                    ? new PointF[] { new(5.5f, 8), new(8, 10.5f), new(10.5f, 8) }
                    : new PointF[] { new(7, 6.8f), new(9.5f, 9), new(7, 11.2f) });
                break;
            case ActionIcon.Note:
                graphics.DrawPolygon(pen, new Point[] { new(3, 2), new(10, 2), new(13, 5), new(13, 14), new(3, 14) });
                graphics.DrawLines(pen, new Point[] { new(10, 2), new(10, 5), new(13, 5) });
                graphics.DrawLine(pen, 6, 8, 10, 8);
                graphics.DrawLine(pen, 6, 11, 10, 11);
                break;
            case ActionIcon.Checkbox:
            case ActionIcon.CheckboxChecked:
                graphics.DrawRectangle(pen, 2.5f, 2.5f, 11, 11);
                if (icon == ActionIcon.CheckboxChecked)
                    graphics.DrawLines(pen, new PointF[] { new(5, 8), new(7, 10), new(11, 6) });
                break;
            case ActionIcon.Bulb:
                using (var bulb = new GraphicsPath())
                {
                    bulb.AddBezier(6, 11, 6, 9, 3.5f, 9, 3.5f, 6);
                    bulb.AddBezier(3.5f, 6, 3.5f, 0.5f, 12.5f, 0.5f, 12.5f, 6);
                    bulb.AddBezier(12.5f, 6, 12.5f, 9, 10, 9, 10, 11);
                    bulb.CloseFigure();
                    graphics.DrawPath(pen, bulb);
                }
                graphics.DrawLine(pen, 6.8f, 14, 9.2f, 14);
                break;
            case ActionIcon.Paperclip:
                graphics.TranslateTransform(8, 8);
                graphics.RotateTransform(39);
                graphics.TranslateTransform(-8, -8);
                using (var clip = new GraphicsPath())
                {
                    clip.AddLine(5, 4.5f, 5, 10.5f);
                    clip.AddArc(5, 7.5f, 6.4f, 6, 180, -180);
                    clip.AddLine(11.4f, 10.5f, 11.4f, 3.8f);
                    clip.AddArc(7.4f, 1.8f, 4, 4, 0, -180);
                    clip.AddLine(7.4f, 3.8f, 7.4f, 10.4f);
                    graphics.DrawPath(pen, clip);
                }
                break;
        }

        graphics.Restore(state);
    }
}
