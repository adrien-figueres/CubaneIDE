using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Cubane.Core.Design;

public enum UiTechnology { Compose, Wpf, Avalonia, WinForms, Html }
public enum UiComponentKind { Text, Button, Input, CheckBox }
public sealed record UiComponent(UiComponentKind Kind, string Text, int Width = 200, int Height = 40);
public sealed record UiDesign(UiTechnology Technology, bool Horizontal, IReadOnlyList<UiComponent> Components);

/// <summary>Adaptateur de code pour un sous-ensemble statique. Aucun code du projet n'est exécuté.
/// L'import n'autorise l'édition que si toute la source peut être reproduite sans perte.</summary>
public static class UiDesignCode
{
    public static string Extension(UiTechnology technology) => technology switch
    {
        UiTechnology.Compose => ".kt", UiTechnology.WinForms => ".cs",
        UiTechnology.Html => ".html", UiTechnology.Avalonia => ".axaml", _ => ".xaml"
    };

    public static string Generate(UiDesign design)
    {
        if (design.Components.Count > 200 || design.Components.Any(c => c.Width is < 24 or > 2000 || c.Height is < 24 or > 2000 || c.Text.Length > 4000))
            throw new ArgumentException("Maximum 200 composants, dimensions de 24 à 2000 et texte de 4000 caractères au plus.");
        return design.Technology switch
        {
            UiTechnology.Compose => Compose(design),
            UiTechnology.WinForms => WinForms(design),
            UiTechnology.Html => Html(design),
            _ => Xaml(design)
        };
    }

    public static bool TryParse(string source, out UiDesign? design)
    {
        design = null;
        if (source.Length > 1_000_000) return false;
        source = source.Replace("\r\n", "\n");
        foreach (var technology in Enum.GetValues<UiTechnology>())
        {
            try
            {
                var candidate = Read(source, technology);
                if (candidate is not null && Generate(candidate).Replace("\r\n", "\n") == source)
                {
                    design = candidate;
                    return true;
                }
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or ArgumentException or JsonException or InvalidOperationException or FormatException or OverflowException or RegexMatchTimeoutException) { }
        }
        return false;
    }

    private static string Literal(string value, bool kotlin = false)
    {
        var literal = JsonSerializer.Serialize(value, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return kotlin ? literal.Replace("$", "\\$").Replace("\\f", "\\u000C") : literal;
    }

    private static string Compose(UiDesign d)
    {
        var lines = new List<string>
        {
            "import androidx.compose.foundation.layout.*", "import androidx.compose.material3.*",
            "import androidx.compose.runtime.*", "import androidx.compose.ui.Modifier", "import androidx.compose.ui.unit.dp",
            "", "@Composable", "fun CubaneComponent() {"
        };
        for (var i = 0; i < d.Components.Count; i++)
        {
            if (d.Components[i].Kind == UiComponentKind.Input) lines.Add($"    var value{i} by remember {{ mutableStateOf({Literal(d.Components[i].Text, true)}) }}");
            if (d.Components[i].Kind == UiComponentKind.CheckBox) lines.Add($"    var checked{i} by remember {{ mutableStateOf(false) }}");
        }
        lines.Add($"    {(d.Horizontal ? "Row" : "Column")}(modifier = Modifier.padding(16.dp), {(d.Horizontal ? "horizontal" : "vertical")}Arrangement = Arrangement.spacedBy(8.dp)) {{");
        for (var i = 0; i < d.Components.Count; i++)
        {
            var c = d.Components[i];
            var size = $"Modifier.size({c.Width}.dp, {c.Height}.dp)";
            var text = Literal(c.Text, true);
            lines.Add(c.Kind switch
            {
                UiComponentKind.Text => $"        Text(text = {text}, modifier = {size})",
                UiComponentKind.Button => $"        Button(onClick = {{ /* Action */ }}, modifier = {size}) {{ Text({text}) }}",
                UiComponentKind.Input => $"        OutlinedTextField(value = value{i}, onValueChange = {{ value{i} = it }}, modifier = {size})",
                _ => $"        Row(modifier = {size}) {{ Checkbox(checked = checked{i}, onCheckedChange = {{ checked{i} = it }}); Text({text}) }}"
            });
        }
        lines.AddRange(["    }", "}", ""]);
        return string.Join('\n', lines);
    }

    private static string WinForms(UiDesign d)
    {
        var lines = new List<string>
        {
            "using System.Drawing;", "using System.Windows.Forms;", "", "public sealed class CubaneComponent : UserControl", "{",
            "    public CubaneComponent()", "    {", "        AutoSize = true;",
            $"        var layout = new FlowLayoutPanel {{ AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.{(d.Horizontal ? "LeftToRight" : "TopDown")}, Padding = new Padding(16) }};"
        };
        foreach (var c in d.Components)
        {
            var type = c.Kind switch { UiComponentKind.Text => "Label", UiComponentKind.Input => "TextBox", UiComponentKind.CheckBox => "CheckBox", _ => "Button" };
            lines.Add($"        layout.Controls.Add(new {type} {{ Text = {Literal(c.Text)}, Size = new Size({c.Width}, {c.Height}), AutoSize = false, Margin = new Padding(0, 0, 8, 8) }});");
        }
        lines.AddRange(["        Controls.Add(layout);", "    }", "}", ""]);
        return string.Join('\n', lines);
    }

    private static string Xaml(UiDesign d)
    {
        XNamespace ns = d.Technology == UiTechnology.Wpf ? "http://schemas.microsoft.com/winfx/2006/xaml/presentation" : "https://github.com/avaloniaui";
        var panel = new XElement(ns + "StackPanel", new XAttribute("Orientation", d.Horizontal ? "Horizontal" : "Vertical"), new XAttribute("Margin", "16"));
        foreach (var c in d.Components)
        {
            var type = c.Kind switch { UiComponentKind.Text => "TextBlock", UiComponentKind.Input => "TextBox", UiComponentKind.CheckBox => "CheckBox", _ => "Button" };
            panel.Add(new XElement(ns + type, new XAttribute(c.Kind is UiComponentKind.Text or UiComponentKind.Input ? "Text" : "Content", c.Text.StartsWith('{') ? "{}" + c.Text : c.Text),
                new XAttribute("Width", c.Width), new XAttribute("Height", c.Height), new XAttribute("Margin", "0,0,8,8")));
        }
        return new XElement(ns + "UserControl", panel).ToString() + "\n";
    }

    private static string Html(UiDesign d)
    {
        var main = new XElement("main", new XAttribute("style", $"display:flex;flex-direction:{(d.Horizontal ? "row" : "column")};gap:8px;padding:16px"));
        foreach (var c in d.Components)
        {
            var element = new XElement(c.Kind switch { UiComponentKind.Text => "span", UiComponentKind.Input => "input", UiComponentKind.CheckBox => "label", _ => "button" },
                new XAttribute("style", $"box-sizing:border-box;width:{c.Width}px;height:{c.Height}px"));
            if (c.Kind == UiComponentKind.Input) element.Add(new XAttribute("value", c.Text));
            else if (c.Kind == UiComponentKind.CheckBox) element.Add(new XElement("input", new XAttribute("type", "checkbox")), c.Text);
            else element.Add(c.Text);
            main.Add(element);
        }
        return "<!DOCTYPE html>\n" + new XElement("html", new XAttribute("lang", "fr"), new XElement("head", new XElement("meta", new XAttribute("charset", "utf-8")),
            new XElement("title", "Composant Cubane")), new XElement("body", main)) + "\n";
    }

    private static UiDesign? Read(string source, UiTechnology technology)
    {
        var components = new List<UiComponent>();
        bool horizontal;
        if (technology is UiTechnology.Wpf or UiTechnology.Avalonia or UiTechnology.Html)
        {
            if (!source.StartsWith('<')) return null;
            // DTD et résolution d'entités externes interdites par le lecteur XML par défaut.
            var xml = source.Replace("<!DOCTYPE html>\n", "");
            if (xml.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)) return null;
            var root = XElement.Parse(xml);
            var panel = technology == UiTechnology.Html ? root.Element("body")?.Element("main") : root.Elements().SingleOrDefault();
            if (panel is null) return null;
            horizontal = technology == UiTechnology.Html ? ((string?)panel.Attribute("style"))?.Contains("flex-direction:row") == true : (string?)panel.Attribute("Orientation") == "Horizontal";
            foreach (var element in panel.Elements())
            {
                var kind = element.Name.LocalName switch
                {
                    "TextBlock" or "span" => UiComponentKind.Text, "TextBox" or "input" => UiComponentKind.Input,
                    "CheckBox" or "label" => UiComponentKind.CheckBox, "Button" or "button" => UiComponentKind.Button,
                    _ => throw new FormatException()
                };
                var text = technology == UiTechnology.Html ? (kind == UiComponentKind.Input ? (string?)element.Attribute("value") : element.Value) : (string?)element.Attribute(kind is UiComponentKind.Text or UiComponentKind.Input ? "Text" : "Content");
                if (technology != UiTechnology.Html && text?.StartsWith("{}") == true) text = text[2..];
                var width = technology == UiTechnology.Html ? Match(element.Attribute("style")?.Value ?? "", @"width:(\d+)px") : (string?)element.Attribute("Width");
                var height = technology == UiTechnology.Html ? Match(element.Attribute("style")?.Value ?? "", @"height:(\d+)px") : (string?)element.Attribute("Height");
                components.Add(new(kind, text ?? "", int.Parse(width ?? ""), int.Parse(height ?? "")));
            }
        }
        else if (technology == UiTechnology.WinForms)
        {
            if (!source.StartsWith("using System.Drawing;")) return null;
            horizontal = source.Contains("FlowDirection.LeftToRight");
            foreach (Match m in Regex.Matches(source, "layout.Controls.Add\\(new (Label|TextBox|CheckBox|Button) \\{ Text = (\"(?:\\\\.|[^\"\\\\])*\"), Size = new Size\\((\\d+), (\\d+)\\)", RegexOptions.None, TimeSpan.FromSeconds(1)))
                components.Add(new(m.Groups[1].Value switch { "Label" => UiComponentKind.Text, "TextBox" => UiComponentKind.Input, "CheckBox" => UiComponentKind.CheckBox, _ => UiComponentKind.Button },
                    JsonSerializer.Deserialize<string>(m.Groups[2].Value)!, int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value)));
        }
        else
        {
            if (!source.StartsWith("import androidx.compose.")) return null;
            horizontal = source.Contains("    Row(modifier = Modifier.padding");
            foreach (var line in source.Split('\n').Where(l => l.StartsWith("        ")))
            {
                var size = Regex.Match(line, @"Modifier.size\((\d+).dp, (\d+).dp\)", RegexOptions.None, TimeSpan.FromSeconds(1));
                if (!size.Success) return null;
                var kind = line.TrimStart() switch
                {
                    var l when l.StartsWith("Text(") => UiComponentKind.Text,
                    var l when l.StartsWith("Button(") => UiComponentKind.Button,
                    var l when l.StartsWith("OutlinedTextField(") => UiComponentKind.Input,
                    _ => UiComponentKind.CheckBox
                };
                var textLine = kind == UiComponentKind.Input ? source.Split('\n').First(l => l.StartsWith($"    var value{components.Count} ")) : line;
                var literal = Regex.Match(textLine, "\"(?:\\\\.|[^\"\\\\])*\"", RegexOptions.None, TimeSpan.FromSeconds(1)).Value;
                components.Add(new(kind, JsonSerializer.Deserialize<string>(literal.Replace("\\$", "$"))!, int.Parse(size.Groups[1].Value), int.Parse(size.Groups[2].Value)));
            }
        }
        return new(technology, horizontal, components);
    }

    private static string Match(string value, string pattern) => Regex.Match(value, pattern, RegexOptions.None, TimeSpan.FromSeconds(1)).Groups[1].Value;
}
