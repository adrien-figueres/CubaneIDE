using Cubane.Core.Text.Syntax;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace Cubane.Core.Tests;

public class SyntaxRegistryTests
{
    private static readonly SyntaxRegistry Syntax = new();
    private static readonly Registry TextMate = new(Syntax);

    [Theory]
    // Grammaires écrites pour Cubane.
    [InlineData("src/Main.kt", "kotlin")]
    [InlineData("build.gradle.kts", "kotlin")]
    [InlineData("Cargo.toml", "toml")]
    [InlineData("Cargo.lock", "toml")]
    [InlineData("api/service.proto", "proto")]
    [InlineData("schema.graphql", "graphql")]
    [InlineData("query.gql", "graphql")]
    [InlineData("main.tf", "hcl")]
    [InlineData("prod.tfvars", "hcl")]
    [InlineData("Main.scala", "scala")]
    [InlineData("build.sbt", "scala")]
    [InlineData("Main.hs", "haskell")]
    [InlineData("build.zig", "zig")]
    [InlineData("build.zig.zon", "zig")]
    [InlineData("lib/app.ex", "elixir")]
    [InlineData("mix.exs", "elixir")]
    [InlineData("mix.lock", "elixir")]
    [InlineData("donnees.csv", "csv")]
    [InlineData("donnees.tsv", "tsv")]
    // Grammaires de TextMateSharp.
    [InlineData("Main.java", "java")]
    [InlineData("index.php", "php")]
    [InlineData("package.json", "json")]
    [InlineData("tsconfig.jsonc", "jsonc")]
    [InlineData("settings.ini", "ini")]
    [InlineData("app.properties", "properties")]
    [InlineData("pom.xml", "xml")]
    [InlineData("Views/MainWindow.XAML", "xml")]
    [InlineData("App.axaml", "xml")]
    [InlineData("Cubane.App.csproj", "xml")]
    [InlineData("docker-compose.yml", "yaml")]
    [InlineData("config.yaml", "yaml")]
    [InlineData("app.js", "javascript")]
    [InlineData("module.mjs", "javascript")]
    [InlineData("App.jsx", "javascriptreact")]
    [InlineData("index.ts", "typescript")]
    [InlineData("composant.spec.ts", "typescript")]
    [InlineData("App.tsx", "typescriptreact")]
    [InlineData("Program.cs", "csharp")]
    [InlineData("build.gradle", "groovy")]
    [InlineData("README.md", "markdown")]
    [InlineData("script.py", "python")]
    [InlineData("main.rs", "rust")]
    [InlineData("style.scss", "scss")]
    [InlineData("install.sh", "shellscript")]
    [InlineData("build.ps1", "powershell")]
    // Noms de fichiers et extensions ajoutés par Cubane.
    [InlineData("Dockerfile", "dockerfile")]
    [InlineData("Dockerfile.dev", "dockerfile")]
    [InlineData("Makefile", "makefile")]
    [InlineData("Gemfile", "ruby")]
    [InlineData("Jenkinsfile", "groovy")]
    [InlineData(".env", "properties")]
    [InlineData(".env.local", "properties")]
    [InlineData(".dockerignore", "ignore")]
    [InlineData("Cubane.slnx", "xml")]
    [InlineData("Strings.resx", "xml")]
    [InlineData("web.config", "xml")]
    [InlineData("App.vue", "html")]
    [InlineData("Composant.svelte", "html")]
    [InlineData("module.mts", "typescript")]
    [InlineData("data.jsonl", "json")]
    public void ForFile_FindsLanguage(string path, string expected)
    {
        var language = Syntax.ForFile(path);
        Assert.NotNull(language);
        Assert.Equal(expected, language.Id);
        Assert.False(string.IsNullOrEmpty(language.ScopeName));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("sans-extension")]
    [InlineData("archive.extension-inconnue")]
    [InlineData("")]
    [InlineData(null)]
    public void ForFile_UnknownIsPlainText(string? path) => Assert.Null(Syntax.ForFile(path));

    [Fact]
    public void ForFile_UsesDisplayName()
    {
        Assert.Equal("Kotlin", Syntax.ForFile("a.kt")!.DisplayName);
        Assert.Equal("XML", Syntax.ForFile("a.xaml")!.DisplayName);
        Assert.Equal("YAML", Syntax.ForFile("a.yml")!.DisplayName);
    }

    public static TheoryData<string> AllLanguageFiles() =>
    [
        "a.kt", "a.toml", "a.proto", "a.graphql", "a.tf", "a.scala", "a.hs", "a.zig", "a.ex", "a.csv", "a.tsv",
        "a.java", "a.php", "a.json", "a.ini", "a.properties", "a.xml", "a.xaml", "a.yml", "a.js", "a.ts", "a.cs",
        "a.html", "a.vue", "a.css", "a.py", "a.rb", "a.go", "a.rs", "a.cpp", "a.sh", "a.ps1", "a.sql", "a.md",
        "Dockerfile", "Makefile", ".gitignore",
    ];

    [Theory]
    [MemberData(nameof(AllLanguageFiles))]
    public void Grammar_LoadsAndTokenizes(string path)
    {
        var language = Syntax.ForFile(path)!;
        var grammar = TextMate.LoadGrammar(language.ScopeName);
        Assert.NotNull(grammar);
        IStateStack? state = null;
        foreach (var line in new[] { "a = \"texte\" // 12 # commentaire", "{ [ ( ) ] }", "" })
        {
            var result = grammar.TokenizeLine(line, state, TimeSpan.FromSeconds(5));
            Assert.NotEmpty(result.Tokens);
            state = result.RuleStack;
        }
    }

    [Theory]
    [InlineData("fun main(args: Array<String>) {", "main", "entity.name.function.kotlin")]
    [InlineData("fun String.shout(): String = uppercase()", "shout", "entity.name.function.kotlin")]
    [InlineData("data class Person(val name: String)", "data", "storage.modifier.kotlin")]
    [InlineData("data class Person(val name: String)", "Person", "entity.name.type.class.kotlin")]
    [InlineData("data class Person(val name: String)", "name", "variable.other.definition.kotlin")]
    [InlineData("    if (x is Int) return null", "if", "keyword.control.kotlin")]
    [InlineData("    if (x is Int) return null", "is", "keyword.operator.expression.kotlin")]
    [InlineData("    if (x is Int) return null", "Int", "entity.name.type.kotlin")]
    [InlineData("    if (x is Int) return null", "null", "constant.language.kotlin")]
    [InlineData("val s = \"Bonjour $user, ${user.age} ans\\n\"", "user", "variable.other.readwrite.kotlin")]
    [InlineData("val s = \"Bonjour $user, ${user.age} ans\\n\"", "\\n", "constant.character.escape.kotlin")]
    [InlineData("val s = \"Bonjour $user, ${user.age} ans\\n\"", "Bonjour", "string.quoted.double.kotlin")]
    [InlineData("@Composable fun Ecran() {}", "Composable", "entity.name.type.annotation.kotlin")]
    [InlineData("val n = 0xFF_FFL + 1_000 // fin", "0xFF_FFL", "constant.numeric.hex.kotlin")]
    [InlineData("val n = 0xFF_FFL + 1_000 // fin", "1_000", "constant.numeric.decimal.kotlin")]
    [InlineData("val n = 0xFF_FFL + 1_000 // fin", "fin", "comment.line.double-slash.kotlin")]
    [InlineData("import kotlinx.coroutines.flow.*", "kotlinx.coroutines.flow.*", "entity.name.namespace.kotlin")]
    [InlineData("list.forEach { println(it) }", "println", "entity.name.function.kotlin")]
    [InlineData("    return MAX_SIZE + Int.MAX_VALUE", "MAX_SIZE", "variable.other.constant.kotlin")]
    public void Kotlin_Scopes(string line, string text, string scope) => AssertScope("a.kt", line, text, scope);

    [Fact]
    public void Kotlin_NestedBlockCommentAndRawString()
    {
        var lines = new[] { "/* a /* b */ toujours */ val x = 1", "val raw = \"\"\"", "  ligne $nom", "\"\"\" + 2" };
        var tokens = Tokenize("a.kt", lines);
        Assert.Contains("comment.block.kotlin", ScopesOf(tokens[0], lines[0], "toujours"));
        Assert.Contains("storage.type.kotlin", ScopesOf(tokens[0], lines[0], "val"));
        Assert.Contains("string.quoted.triple.kotlin", ScopesOf(tokens[2], lines[2], "ligne"));
        Assert.Contains("variable.other.readwrite.kotlin", ScopesOf(tokens[2], lines[2], "nom"));
        Assert.DoesNotContain("string.quoted.triple.kotlin", ScopesOf(tokens[3], lines[3], "2"));
    }

    [Theory]
    [InlineData("[package]", "package", "entity.name.tag.table.toml")]
    [InlineData("[[bin]]", "bin", "entity.name.tag.table.toml")]
    [InlineData("name = \"cubane\" # nom", "name", "support.type.property-name.toml")]
    [InlineData("name = \"cubane\" # nom", "cubane", "string.quoted.double.basic.toml")]
    [InlineData("name = \"cubane\" # nom", "nom", "comment.line.number-sign.toml")]
    [InlineData("serde = { version = \"1.0\", features = [\"derive\"] }", "features", "support.type.property-name.toml")]
    [InlineData("enabled = true", "true", "constant.language.boolean.toml")]
    [InlineData("count = 1_000", "1_000", "constant.numeric.toml")]
    [InlineData("date = 1979-05-27T07:32:00Z", "1979-05-27T07:32:00Z", "constant.numeric.datetime.toml")]
    public void Toml_Scopes(string line, string text, string scope) => AssertScope("a.toml", line, text, scope);

    [Theory]
    [InlineData("a.proto", "message Person {", "Person", "entity.name.type.proto")]
    [InlineData("a.proto", "  repeated string emails = 3;", "repeated", "storage.modifier.proto")]
    [InlineData("a.proto", "  repeated string emails = 3;", "string", "storage.type.primitive.proto")]
    [InlineData("a.proto", "  rpc GetUser (Req) returns (User);", "GetUser", "entity.name.function.proto")]
    [InlineData("a.graphql", "type Query {", "Query", "entity.name.type.graphql")]
    [InlineData("a.graphql", "  user(id: ID!): User @deprecated", "ID", "support.type.builtin.graphql")]
    [InlineData("a.graphql", "  user(id: ID!): User @deprecated", "@deprecated", "entity.other.attribute-name.directive.graphql")]
    [InlineData("a.graphql", "query Utilisateur($id: ID!) {", "$id", "variable.other.graphql")]
    [InlineData("a.tf", "resource \"aws_instance\" \"web\" {", "resource", "storage.type.block.hcl")]
    [InlineData("a.tf", "resource \"aws_instance\" \"web\" {", "aws_instance", "string.quoted.double.hcl")]
    [InlineData("a.tf", "  ami = var.ami_id # commentaire", "ami", "variable.other.property.hcl")]
    [InlineData("a.tf", "  ami = var.ami_id # commentaire", "var", "variable.language.hcl")]
    [InlineData("a.tf", "  name = \"web-${var.env}\"", "env", "meta.template.expression.hcl")]
    public void OtherOwnGrammars_Scopes(string path, string line, string text, string scope) => AssertScope(path, line, text, scope);

    [Theory]
    [InlineData("a.scala", "case class Point(x: Int, y: Int)", "Point", "entity.name.type.class.scala")]
    [InlineData("a.scala", "case class Point(x: Int, y: Int)", "case", "keyword.control.scala")]
    [InlineData("a.scala", "  def distance(p: Point): Double = 0.5", "distance", "entity.name.function.scala")]
    [InlineData("a.scala", "  def distance(p: Point): Double = 0.5", "0.5", "constant.numeric.decimal.scala")]
    [InlineData("a.scala", "val msg = s\"Bonjour $nom, ${age + 1}\"", "nom", "variable.other.readwrite.scala")]
    [InlineData("a.scala", "val msg = s\"Bonjour $nom, ${age + 1}\"", "Bonjour", "string.quoted.double.interpolated.scala")]
    [InlineData("a.scala", "import scala.collection.mutable", "scala.collection.mutable", "entity.name.namespace.scala")]
    [InlineData("a.scala", "given ord: Ordering[Int] = Ordering.Int // fin", "fin", "comment.line.double-slash.scala")]
    [InlineData("a.hs", "module Main where", "Main", "entity.name.namespace.haskell")]
    [InlineData("a.hs", "import qualified Data.Map as M", "Data.Map", "entity.name.namespace.haskell")]
    [InlineData("a.hs", "fact :: Integer -> Integer", "fact", "entity.name.function.haskell")]
    [InlineData("a.hs", "fact :: Integer -> Integer", "Integer", "entity.name.type.haskell")]
    [InlineData("a.hs", "fact n = if n == 0 then 1 else n * fact (n - 1) -- récursif", "then", "keyword.control.haskell")]
    [InlineData("a.hs", "fact n = if n == 0 then 1 else n * fact (n - 1) -- récursif", "récursif", "comment.line.double-dash.haskell")]
    [InlineData("a.hs", "main = putStrLn \"Bonjour\" {- bloc -}", "bloc", "comment.block.haskell")]
    [InlineData("a.hs", "{-# LANGUAGE OverloadedStrings #-}", "LANGUAGE", "meta.preprocessor.haskell")]
    [InlineData("a.hs", "x' = 'a'", "'a'", "string.quoted.single.haskell")]
    [InlineData("a.zig", "pub fn main() !void {", "main", "entity.name.function.zig")]
    [InlineData("a.zig", "pub fn main() !void {", "pub", "storage.modifier.zig")]
    [InlineData("a.zig", "pub fn main() !void {", "void", "storage.type.primitive.zig")]
    [InlineData("a.zig", "const std = @import(\"std\");", "@import", "support.function.builtin.zig")]
    [InlineData("a.zig", "const std = @import(\"std\");", "std", "variable.other.definition.zig")]
    [InlineData("a.zig", "    var x: u32 = 0xFF; // compteur", "u32", "storage.type.primitive.zig")]
    [InlineData("a.zig", "    var x: u32 = 0xFF; // compteur", "compteur", "comment.line.double-slash.zig")]
    [InlineData("a.zig", "    defer allocator.free(buf);", "defer", "keyword.control.zig")]
    [InlineData("a.ex", "defmodule MonApp.Serveur do", "MonApp.Serveur", "entity.name.type.class.elixir")]
    [InlineData("a.ex", "defmodule MonApp.Serveur do", "do", "keyword.control.elixir")]
    [InlineData("a.ex", "  def saluer(nom) when is_binary(nom), do: \"Bonjour #{nom}\"", "saluer", "entity.name.function.elixir")]
    [InlineData("a.ex", "  def saluer(nom) when is_binary(nom), do: \"Bonjour #{nom}\"", "when", "keyword.control.elixir")]
    [InlineData("a.ex", "  def saluer(nom) when is_binary(nom), do: \"Bonjour #{nom}\"", "do:", "constant.language.symbol.elixir")]
    [InlineData("a.ex", "  def saluer(nom) when is_binary(nom), do: \"Bonjour #{nom}\"", "Bonjour", "string.quoted.double.elixir")]
    [InlineData("a.ex", "  @moduledoc false", "@moduledoc", "variable.other.constant.module-attribute.elixir")]
    [InlineData("a.ex", "  {:ok, pid} = GenServer.start_link(__MODULE__, []) # lancement", ":ok", "constant.language.symbol.elixir")]
    [InlineData("a.ex", "  {:ok, pid} = GenServer.start_link(__MODULE__, []) # lancement", "lancement", "comment.line.number-sign.elixir")]
    [InlineData("a.ex", "  liste |> Enum.map(&(&1 * 2))", "|>", "keyword.operator.elixir")]
    [InlineData("a.ex", "  ~r/^[a-z]+$/i", "~r/^[a-z]+$/i", "string.other.sigil.elixir")]
    public void OtherLanguages_Scopes(string path, string line, string text, string scope) => AssertScope(path, line, text, scope);

    [Theory]
    [InlineData("a.csv", "nom,\"Dupont, Jean\",42,,fin", "nom", "keyword.other.column.csv")]
    [InlineData("a.csv", "nom,\"Dupont, Jean\",42,,fin", "Jean", "string.unquoted.column.csv")]
    [InlineData("a.csv", "nom,\"Dupont, Jean\",42,,fin", "42", "entity.name.function.column.csv")]
    [InlineData("a.csv", "nom,\"Dupont, Jean\",42,,fin", "fin", "variable.other.column.csv")]
    [InlineData("a.tsv", "nom	prénom	âge", "âge", "entity.name.function.column.tsv")]
    public void Csv_ColorsEachColumn(string path, string line, string text, string scope) => AssertScope(path, line, text, scope);

    [Fact]
    public void Csv_ManyColumnsAndQuotedQuotes()
    {
        var line = string.Join(",", Enumerable.Range(1, 14).Select(i => $"c{i}")) + ",\"il dit \"\"oui\"\"\"";
        var tokens = Tokenize("a.csv", [line])[0];
        Assert.Contains("keyword.other.column.csv", ScopesOf(tokens, line, "c1,"));
        Assert.Contains("entity.name.tag.column.csv", ScopesOf(tokens, line, "c10"));
        Assert.Contains("entity.name.tag.column.csv", ScopesOf(tokens, line, "oui"));
        Assert.Contains("string.unquoted.column.csv", ScopesOf(Tokenize("a.csv", ["a,\"x \"\"y\"\" z\",b"])[0], "a,\"x \"\"y\"\" z\",b", "z"));
    }

    [Fact]
    public void OwnLanguages_AreAllEmbedded()
    {
        foreach (var language in SyntaxRegistry.OwnLanguages)
        {
            using var stream = SyntaxRegistry.OpenOwnGrammar(language.ScopeName);
            Assert.NotNull(stream);
            Assert.Equal(language.ScopeName, TextMate.LoadGrammar(language.ScopeName)?.GetScopeName());
        }
    }

    private static void AssertScope(string path, string line, string text, string scope) =>
        Assert.Contains(scope, ScopesOf(Tokenize(path, [line])[0], line, text));

    private static List<IToken[]> Tokenize(string path, string[] lines)
    {
        var grammar = TextMate.LoadGrammar(Syntax.ForFile(path)!.ScopeName);
        Assert.NotNull(grammar);
        var result = new List<IToken[]>();
        IStateStack? state = null;
        foreach (var line in lines)
        {
            var tokenized = grammar.TokenizeLine(line, state, TimeSpan.FromSeconds(5));
            result.Add(tokenized.Tokens);
            state = tokenized.RuleStack;
        }
        return result;
    }

    /// <summary>Portées du jeton qui contient la première occurrence de <paramref name="text"/> dans la ligne.</summary>
    private static List<string> ScopesOf(IToken[] tokens, string line, string text)
    {
        var index = line.IndexOf(text, StringComparison.Ordinal);
        Assert.True(index >= 0, $"« {text} » absent de la ligne");
        var token = tokens.FirstOrDefault(t => t.StartIndex <= index && index < t.EndIndex);
        Assert.NotNull(token);
        return token.Scopes;
    }
}
