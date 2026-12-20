using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Acornima;
using Xunit;

namespace Jellyfin.Plugin.DropOff.Tests;

/// <summary>A typo or an unsafe construct in the page fails the build instead of a browser.</summary>
public sealed class EmbeddedPageTests
{
    private static readonly string _html = Read();

    [Fact]
    public void TheScriptParsesAndNeverWritesHtml()
    {
        var script = Regex.Match(_html, "<script[^>]*>(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
        new Parser(new ParserOptions { EcmaVersion = EcmaVersion.ES2022 }).ParseScript(script);
        Assert.DoesNotMatch(@"\.(innerHTML|outerHTML)\s*=|insertAdjacentHTML|document\.write|\beval\(", script);

        // Jellyfin would replace it when serving the page.
        Assert.DoesNotContain("${", _html, StringComparison.Ordinal);
    }

    [Fact]
    public void BothLanguagesHaveEveryText()
    {
        var english = _html.IndexOf("                en: {", StringComparison.Ordinal);
        var french = Keys(_html[_html.IndexOf("                fr: {", StringComparison.Ordinal)..english]);
        var other = Keys(_html[english.._html.IndexOf("            function get(id)", StringComparison.Ordinal)]);
        Assert.Equal(french, other);

        var used = Regex.Matches(_html, "data-(?:t|label)=\"(\\w+)\"").Concat(Regex.Matches(_html, @"\bt\('(\w+)'[,)]"))
            .Select(match => match.Groups[1].Value);
        Assert.Empty(used.Except(french));
    }

    private static string[] Keys(string block)
        => Regex.Matches(block, @"(?:^\s+|', )(\w+): '", RegexOptions.Multiline).Select(match => match.Groups[1].Value).Order().ToArray();

    private static string Read()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("Jellyfin.Plugin.DropOff.Web.configPage.html")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
