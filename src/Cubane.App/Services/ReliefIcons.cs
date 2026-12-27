using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Cubane.App.Services;

/// <summary>Petites illustrations vectorielles partagées, composées une fois par thème sur une grille de 24 unités.</summary>
internal static class ReliefIcons
{
    public static void Register(ResourceDictionary resources, bool dark, Color accent, Color accentText, Color jade, Color amber)
    {
        var warm = Material(accent);
        var green = Material(jade);
        var gold = Material(amber);
        var slate = Material(Color.Parse(dark ? "#ACB5C9" : "#59637C"));
        var ink = new SolidColorBrush(Color.Parse(dark ? "#30272B" : "#FFF9EC"));
        var glint = new SolidColorBrush(Color.FromArgb(155, 255, 255, 255));
        var side = new SolidColorBrush(Color.Parse(dark ? "#88462719" : "#66341B10"));

        void Icon(string name, Action<DrawingContext> paint)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
                paint(dc);
            }
            resources["Relief" + name] = new DrawingImage { Drawing = group };
        }

        static Pen Line(IBrush brush, double width) =>
            new(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        void Face(DrawingContext dc, IBrush brush, string path)
        {
            var shape = Geometry.Parse(path);
            using (dc.PushTransform(Matrix.CreateTranslation(0, 1.6)))
            {
                dc.DrawGeometry(brush, null, shape);
                dc.DrawGeometry(side, null, shape);
            }
            dc.DrawGeometry(brush, null, shape);
        }

        void Detail(DrawingContext dc, string path, IBrush brush, double width = 1.8) =>
            dc.DrawGeometry(null, Line(brush, width), Geometry.Parse(path));

        Icon("Minimize", dc =>
        {
            Face(dc, gold, "M4 9.5H20A1.7 1.7 0 0 1 20 12.9H4A1.7 1.7 0 0 1 4 9.5Z");
            Detail(dc, "M4 10.3H18", glint, 1);
        });
        Icon("Maximize", dc =>
        {
            Face(dc, green, "M5 2H19Q21 2 21 4V18Q21 20 19 20H5Q3 20 3 18V4Q3 2 5 2Z M6 5V17H18V5Z");
            Detail(dc, "M4 9V4Q4 3 5 3H17", glint, 1);
        });
        Icon("Restore", dc =>
        {
            Face(dc, green, "M7 2H20Q22 2 22 4V16H19V5H7Z");
            Face(dc, green, "M4 7H16Q17 7 17 8V20Q17 21 16 21H4Q2 21 2 19V9Q2 7 4 7Z M5 10V18H14V10Z");
            Detail(dc, "M3 13V9Q3 8 4 8H14M8 3H19", glint, 1);
        });
        void CloseMark(DrawingContext dc, IBrush surface)
        {
            Face(dc, surface, "M4 6A2.12 2.12 0 0 1 7 3L12 8L17 3A2.12 2.12 0 0 1 20 6L15 11L20 16A2.12 2.12 0 0 1 17 19L12 14L7 19A2.12 2.12 0 0 1 4 16L9 11Z");
            Detail(dc, "M5 4L10 9M14 9L19 4", glint, 1);
        }
        var coral = Material(Color.Parse(dark ? "#FA937F" : "#B6362B"));
        Icon("WindowClose", dc => CloseMark(dc, coral));
        Icon("WindowCloseHover", dc => CloseMark(dc, Brushes.White));

        void PlusMark(DrawingContext dc, IBrush surface)
        {
            Face(dc, surface, "M10 9V3A2 2 0 0 1 14 3V9H20A2 2 0 0 1 20 13H14V19A2 2 0 0 1 10 19V13H4A2 2 0 0 1 4 9Z");
            Detail(dc, "M4 10H11V3M15 10H19", glint, 1);
        }
        Icon("NewConversation", dc => PlusMark(dc, Material(accentText)));
        Icon("TreePlus", dc => PlusMark(dc, green));
        Icon("TreeRight", dc =>
        {
            Face(dc, slate, "M6 5A2.12 2.12 0 0 1 9 2L18 11L9 20A2.12 2.12 0 0 1 6 17L12 11Z");
            Detail(dc, "M7 3L15 11L8 18", glint, 1);
        });
        Icon("TreeDown", dc =>
        {
            Face(dc, slate, "M3 9A2.12 2.12 0 0 1 6 6L12 12L18 6A2.12 2.12 0 0 1 21 9L12 18Z");
            Detail(dc, "M4 7L12 15L20 7", glint, 1);
        });
        Icon("TreeTrash", dc =>
        {
            Face(dc, coral, "M5 8H19L18 19Q18 21 16 21H8Q6 21 6 19Z");
            Detail(dc, "M9 10L9.5 18M15 10L14.5 18", side, 2);
            Face(dc, coral, "M4 4H9V3Q9 1 11 1H13Q15 1 15 3V4H20A1.5 1.5 0 0 1 20 7H4A1.5 1.5 0 0 1 4 4Z");
            Detail(dc, "M4 5H18M7 10L7.6 18", glint, 1);
        });

        Icon("Menu", dc =>
        {
            for (int row = 0; row < 3; row++)
            {
                using var offset = dc.PushTransform(Matrix.CreateTranslation(0, row * 8));
                Face(dc, warm, "M2.5 1.7H21.5A1.5 1.5 0 0 1 21.5 4.7H2.5A1.5 1.5 0 0 1 2.5 1.7Z");
                Detail(dc, "M3 2.4H18", glint, .9);
            }
        });
        Icon("Chat", dc =>
        {
            Face(dc, warm, "M6 3H18Q23 3 23 8V13Q23 18 18 18H11L5 22V18Q1 17 1 13V8Q1 3 6 3Z");
            Detail(dc, "M4 6Q5 4.5 8 4.5H16", glint, 1.2);
            Detail(dc, "M6 9H18M6 13H13", ink);
        });
        void Folder(DrawingContext dc, string? mark = null)
        {
            Face(dc, gold, "M2 17V5Q2 3 4 3H9L12 6H20Q22 6 22 8V17Z");
            dc.DrawRectangle(Brushes.FloralWhite, null, new Rect(4, 7, 16, 8), 1, 1);
            Face(dc, gold, "M1 11Q1 9 3 9H21Q23 9 23 11L21.5 18Q21 20 19 20H5Q3 20 2.5 18Z");
            Detail(dc, "M4 10.3H20", glint, 1.3);
            if (mark != null) Detail(dc, mark, ink, 2);
        }
        Icon("Folder", dc => Folder(dc));
        Icon("FolderLink", dc => Folder(dc, "M8 15H16M12 12V18"));
        Icon("FolderRemove", dc => Folder(dc, "M8 15H16"));
        Icon("Move", dc => Folder(dc, "M8 15H16M13 12L16 15L13 18"));
        Icon("Code", dc =>
        {
            var brackets = Geometry.Parse("M7 6L2 11L7 16M17 6L22 11L17 16M14 3L10 19");
            using (dc.PushTransform(Matrix.CreateTranslation(0, 1.6)))
                dc.DrawGeometry(null, Line(side, 3.2), brackets);
            dc.DrawGeometry(null, Line(green, 3.2), brackets);
            Detail(dc, "M6.7 5.3L1.8 10.3M17.3 5.3L22 10.1M13.5 2.8L12 9", glint, .85);
        });
        Icon("Terminal", dc =>
        {
            Face(dc, slate, "M4 3H20Q23 3 23 6V17Q23 20 20 20H4Q1 20 1 17V6Q1 3 4 3Z");
            dc.DrawRectangle(new SolidColorBrush(Color.Parse("#282635")), null, new Rect(3, 7, 18, 11), 1, 1);
            Detail(dc, "M5 5H8", glint, 1.4);
            Detail(dc, "M6 10L9 12.5L6 15M12 15H17", Brushes.MintCream);
        });
        void Lens(DrawingContext dc, string? mark = null)
        {
            Detail(dc, "M15 15L21 21", side, 4);
            Detail(dc, "M15 14L21 20", gold, 3.5);
            dc.DrawEllipse(slate, Line(side, 1.4), new Point(9.5, 10.5), 8, 8);
            dc.DrawEllipse(new SolidColorBrush(Color.Parse("#34455A")), Line(slate, 2.6), new Point(9.5, 9.5), 7.5, 7.5);
            if (mark is null) Detail(dc, "M5.5 9Q6 5.5 10 5.5", glint);
            else Detail(dc, mark, Brushes.White, 2);
        }
        Icon("Search", dc => Lens(dc));
        Icon("ZoomIn", dc => Lens(dc, "M6 9.5H13M9.5 6V13"));
        Icon("ZoomOut", dc => Lens(dc, "M6 9.5H13"));
        Icon("ZoomReset", dc => Lens(dc, "M6 7.5H13M6 11.5H13"));
        Icon("Compose", dc =>
        {
            Face(dc, gold, "M2 21L4 14L16 2Q18 0 20 2L22 4Q23 6 21 8L9 20Z");
            Detail(dc, "M6 14L16 4", glint, 1.4);
            Detail(dc, "M15 5L19 9M4 19L5 18", ink);
        });
        Icon("Eye", dc =>
        {
            Face(dc, slate, "M1 11Q12 -5 23 11Q12 27 1 11Z");
            dc.DrawEllipse(ink, null, new Point(12, 11), 5, 5);
            dc.DrawEllipse(green, null, new Point(12, 11), 3.4, 3.4);
            dc.DrawEllipse(Brushes.White, null, new Point(11, 10), 1.2, 1.2);
        });
        Icon("Account", dc =>
        {
            Face(dc, green, "M2 19Q3 13 12 13Q21 13 22 19Q22 21 19 21H5Q2 21 2 19Z");
            dc.DrawEllipse(side, null, new Point(12, 8), 5, 5);
            dc.DrawEllipse(gold, null, new Point(12, 6.5), 5, 5);
            Detail(dc, "M9 5Q10 3 12 3", glint, 1.2);
        });
        Icon("Attachment", dc =>
        {
            const string wire = "M22 10L12 20A6 6 0 0 1 3.5 11.5L12 3A4 4 0 0 1 17.7 8.7L9 17.4A2 2 0 0 1 6.2 14.6L14 6.8";
            using (dc.PushTransform(Matrix.CreateTranslation(0, 1)))
                Detail(dc, wire, side, 2.4);
            Detail(dc, wire, slate, 2.2);
            Detail(dc, "M4 11L11 4M14 17L21 10", glint, .85);
        });
        Icon("Sparkle", dc =>
        {
            Face(dc, warm, "M10 1Q11 9 19 10Q11 11 10 20Q9 11 1 10Q9 9 10 1Z");
            Face(dc, gold, "M19 13Q20 17 24 17Q20 18 19 22Q18 18 14 17Q18 16 19 13Z");
            Detail(dc, "M7 10L10 8", glint, 1.2);
        });
        Icon("Plan", dc =>
        {
            Face(dc, gold, "M5 4H19Q21 4 21 6V18Q21 21 18 21H6Q3 21 3 18V6Q3 4 5 4Z");
            dc.DrawRectangle(slate, null, new Rect(8, 1, 8, 5), 2, 2);
            Detail(dc, "M7 10H17M7 14H17M7 18H13", ink);
        });
        Icon("Bug", dc =>
        {
            Detail(dc, "M10 6L7 2M14 6L17 2M2 8L6 11M2 14H6M2 20L6 17M22 8L18 11M22 14H18M22 20L18 17", slate, 2.4);
            Face(dc, warm, "M5 12Q5 5 12 5Q19 5 19 12V14Q19 21 12 21Q5 21 5 14Z");
            Detail(dc, "M6 11H18M12 11V20", ink, 1.5);
            Detail(dc, "M8 9Q9 7 12 7", glint, 1.4);
        });
        Icon("Files", dc =>
        {
            Face(dc, slate, "M2 6H16V21H4Q2 21 2 19Z");
            Face(dc, gold, "M7 2H16L22 8V18Q22 20 20 20H7Z");
            dc.DrawGeometry(glint, null, Geometry.Parse("M16 2V8H22Z"));
            Detail(dc, "M10 11H18M10 15H16", ink);
        });
        Icon("Check", dc =>
        {
            Face(dc, green, "M6 2H18Q22 2 22 6V16Q22 21 18 21H6Q2 21 2 16V6Q2 2 6 2Z");
            Detail(dc, "M5 4H17", glint, 1.2);
            Detail(dc, "M6.5 11L10.5 15L18 7.5", ink, 2.7);
        });

        // Menus : la silhouette reste lisible dans la colonne étroite réservée aux icônes.
        void Medallion(string name, IBrush surface, string symbol) => Icon(name, dc =>
        {
            Face(dc, surface, "M2 11A10 10 0 1 1 22 11A10 10 0 1 1 2 11Z");
            Detail(dc, "M5 7Q7 3 12 3", glint, 1.25);
            Detail(dc, symbol, ink, 2);
        });
        Medallion("Clock", gold, "M12 6V11L16 14");
        Medallion("Info", slate, "M12 6V6.4M10 10H12V16M10 16H14");
        Medallion("Globe", green, "M3 11H21M12 2Q4 11 12 20Q20 11 12 2");
        Medallion("Usage", green, "M6 14A6 6 0 0 1 18 14M12 15L15 10");
        Icon("Settings", dc =>
        {
            Detail(dc, "M3 7H21M3 17H21", slate, 3);
            foreach (var p in new[] { new Point(15, 7), new Point(8, 17) })
            {
                dc.DrawEllipse(side, null, p + new Vector(0, 1.4), 4, 4);
                dc.DrawEllipse(gold, null, p, 4, 4);
                dc.DrawEllipse(glint, null, p - new Vector(1, 1), 1.3, 1.3);
            }
        });
        Icon("Palette", dc =>
        {
            Face(dc, gold, "M12 1C-2 1 -2 21 12 21C17 21 11 15 17 15C26 15 23 1 12 1Z");
            dc.DrawEllipse(slate, null, new Point(6, 12), 2.3, 2.3);
            dc.DrawEllipse(green, null, new Point(10, 6), 2.3, 2.3);
            dc.DrawEllipse(ink, null, new Point(17, 8), 2.3, 2.3);
        });
        Icon("Play", dc => Face(dc, green, "M5 4Q5 1 8 2L21 10Q23 11 21 13L8 21Q5 22 5 19Z"));
        Icon("Git", dc =>
        {
            Detail(dc, "M6 4V19M6 15C6 10 18 14 18 6", slate, 2.8);
            foreach (var p in new[] { new Point(6, 4), new Point(6, 19), new Point(18, 5) })
            {
                dc.DrawEllipse(side, null, p + new Vector(0, 1.3), 3.2, 3.2);
                dc.DrawEllipse(warm, null, p, 3.2, 3.2);
            }
        });
        Icon("Office", dc =>
        {
            Face(dc, slate, "M3 3Q3 1 5 1H14Q16 1 16 3V21H3Z");
            Face(dc, gold, "M13 9H20Q21 9 21 10V21H13Z");
            foreach (var y in new[] { 4.5, 9, 13.5 })
            {
                dc.DrawRectangle(glint, null, new Rect(5.5, y, 2.6, 2.6), .5, .5);
                dc.DrawRectangle(glint, null, new Rect(9.6, y, 2.6, 2.6), .5, .5);
            }
            dc.DrawRectangle(ink, null, new Rect(15.6, 15.5, 3, 5.5), .6, .6);
        });
        Icon("Toolbox", dc =>
        {
            Detail(dc, "M8 7V3H16V7", slate, 3);
            Face(dc, warm, "M2 6H22V20H2Z");
            Detail(dc, "M3 12H21", side);
            dc.DrawRectangle(ink, null, new Rect(10, 10, 4, 5), 1, 1);
        });
        Icon("Incognito", dc =>
        {
            Face(dc, slate, "M2 10L6 8L9 2L15 2L18 8L22 10Z");
            Detail(dc, "M2 15H22", slate);
            dc.DrawEllipse(warm, Line(slate, 2), new Point(7, 17), 4, 4);
            dc.DrawEllipse(warm, Line(slate, 2), new Point(17, 17), 4, 4);
        });
        Icon("Output", dc =>
        {
            Face(dc, slate, "M1 4H23V20H1Z");
            Detail(dc, "M5 9H19M5 14H14", ink, 2.2);
        });
        Icon("Picture", dc =>
        {
            Face(dc, slate, "M2 3H22V20H2Z");
            dc.DrawEllipse(gold, null, new Point(16, 8), 3, 3);
            Face(dc, green, "M2 16L8 9L14 16L18 13L22 17V20H2Z");
        });
        Icon("FilePlus", dc =>
        {
            Face(dc, green, "M4 1H14L21 8V21H4Z");
            dc.DrawGeometry(glint, null, Geometry.Parse("M14 1V8H21Z"));
            Detail(dc, "M8 14H17M12.5 10V18", ink, 2.2);
        });
        void Disk(DrawingContext dc)
        {
            Face(dc, slate, "M3 2H17L21 6V20H3Z");
            dc.DrawRectangle(ink, null, new Rect(7, 2, 9, 6));
            dc.DrawRectangle(glint, null, new Rect(7, 12, 10, 8), 1, 1);
        }
        Icon("Save", Disk);
        Icon("SaveAll", dc =>
        {
            Face(dc, green, "M8 1H19L23 5V15H8Z");
            using (dc.PushTransform(Matrix.CreateScale(.8, .8) * Matrix.CreateTranslation(-1, 5)))
                Disk(dc);
        });
        Icon("SaveAs", dc =>
        {
            Disk(dc);
            Face(dc, gold, "M11 21L12 16L20 8L24 12L16 20Z");
        });

        // Les signes d’édition réutilisent les tracés de Cubane. Une tranche décalée
        // sous le trait garde les ouvertures et les espaces entre lignes.
        void RaisedStroke(string name, IBrush surface, double width = 2.6)
        {
            if (Application.Current?.TryFindResource("Icon" + name, out var value) != true || value is not Geometry shape)
                return;
            Icon(name, dc =>
            {
                using (dc.PushTransform(Matrix.CreateTranslation(0, 1.3)))
                {
                    dc.DrawGeometry(null, Line(surface, width), shape);
                    dc.DrawGeometry(null, Line(side, width), shape);
                }
                dc.DrawGeometry(null, Line(surface, width), shape);
            });
        }
        foreach (var name in new[] { "ArrowUp", "ArrowDown", "Branch", "Export", "Goto", "Refresh",
                     "LineFeed", "Return", "CarriageReturn", "Plus", "Replace" })
            RaisedStroke(name, green);
        foreach (var name in new[] { "Activity", "Text", "Close", "Exit", "Collapse" })
            RaisedStroke(name, warm, 2.9);
        foreach (var name in new[] { "Copy", "Trash", "Hash", "Wrap", "Format", "LineNumbers", "Section" })
            RaisedStroke(name, slate, 2);

        resources["CubaneProjectFace"] = gold;
        resources["CubaneSectionFace"] = green;
        resources["CubaneCubeFace"] = warm;
    }

    private static LinearGradientBrush Material(Color color) => new()
    {
        StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
        GradientStops = new GradientStops
        {
            new(ThemeManager.Mix(color, Colors.White, .46), 0),
            new(color, .48),
            new(ThemeManager.Mix(color, Colors.Black, .26), 1)
        }
    };
}
