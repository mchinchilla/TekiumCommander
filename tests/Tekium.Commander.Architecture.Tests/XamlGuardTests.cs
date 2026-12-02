using Xunit;

namespace Tekium.Commander.Architecture.Tests;

/// <summary>Invariants 8 and 10 over every view in src/, plus proof that each rule fires.</summary>
public sealed class XamlGuardTests
{
    public static TheoryData<string> Views() =>
        [.. Directory.EnumerateFiles(Path.Combine(Repository.Root, "src"), "*.axaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(Repository.Root, path))];

    [Theory]
    [MemberData(nameof(Views))]
    public void ViewHasNoLiteralsAndIsDirectionNeutral(string relativePath)
    {
        List<string> problems = XamlRules.Check(File.ReadAllText(Path.Combine(Repository.Root, relativePath)));

        Assert.True(problems.Count == 0, relativePath + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void ThereAreViewsToCheck() => Assert.True(Views().Count >= 4);

    [Theory]
    [InlineData("""<TextBlock Text="Hello" />""", "literal Text")]
    [InlineData("""<Button Content="OK" />""", "literal Content")]
    [InlineData("""<TextBlock>Hello</TextBlock>""", "literal text")]
    [InlineData("""<Window Title="Other" />""", "literal Title")]
    [InlineData("""<TextBlock Title="TekiumCommander" />""", "literal Title")]
    [InlineData("""<Border HorizontalAlignment="Left" />""", "invariant 10")]
    [InlineData("""<TextBlock TextAlignment="Right" />""", "invariant 10")]
    [InlineData("""<Border Margin="8,0,0,0" />""", "asymmetric Margin")]
    [InlineData("""<Style><Setter Property="Padding" Value="4,2,0,2" /></Style>""", "asymmetric Padding")]
    [InlineData("""<Style><Setter Property="HorizontalAlignment" Value="Right" /></Style>""", "invariant 10")]
    public void EachRuleFires(string fragment, string expected)
    {
        List<string> problems = XamlRules.Check(Wrap(fragment));

        Assert.Contains(problems, problem => problem.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""<Window Title="TekiumCommander" />""")]
    [InlineData("""<TextBlock Text="{Binding Strings.PanelColumnName}" />""")]
    [InlineData("""<TextBlock Text="F10" />""")]
    [InlineData("""<Border Margin="8,4" Padding="4,2,4,6" HorizontalAlignment="Stretch" TextAlignment="End" />""")]
    [InlineData("""<StreamGeometry>M0,0 L1,1 Z</StreamGeometry>""")]
    public void AllowedFormsPass(string fragment) => Assert.Empty(XamlRules.Check(Wrap(fragment)));

    private static string Wrap(string fragment) => $"""<Root xmlns="https://github.com/avaloniaui">{fragment}</Root>""";
}
