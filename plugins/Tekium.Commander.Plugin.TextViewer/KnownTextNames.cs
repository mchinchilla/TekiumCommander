using System.Collections.Frozen;

namespace Tekium.Commander.Plugin.TextViewer;

/// <summary>
/// Names that say "text": source code, markup, configuration and data formats, and well-known files without an
/// extension. They only raise the confidence; the content still decides (docs/adr/0035 §4).
/// </summary>
internal static class KnownTextNames
{
    private static readonly FrozenSet<string> Extensions = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "txt", "text", "md", "markdown", "mdx", "rst", "adoc", "asciidoc", "org", "tex", "latex", "sty", "cls",
        "bib", "log", "out", "err", "csv", "tsv", "psv", "json", "jsonc", "json5", "ndjson", "jsonl", "geojson",
        "webmanifest", "ipynb", "xml", "xsd", "xsl", "xslt", "xaml", "axaml", "svg", "plist", "resx", "config",
        "manifest", "nuspec", "csproj", "vbproj", "fsproj", "vcxproj", "sqlproj", "props", "targets", "sln", "slnx",
        "proj", "yaml", "yml", "toml", "ini", "cfg", "conf", "cnf", "properties", "env", "editorconfig", "gitignore",
        "gitattributes", "gitmodules", "gitconfig", "dockerignore", "npmrc", "nvmrc", "htaccess", "html", "htm",
        "xhtml", "shtml", "cshtml", "vbhtml", "razor", "aspx", "ascx", "asax", "ashx", "master", "jsp", "jspx",
        "php", "phtml", "php3", "php4", "php5", "phps", "erb", "haml", "slim", "pug", "jade", "mustache", "hbs",
        "handlebars", "twig", "liquid", "njk", "ejs", "vue", "svelte", "astro", "css", "scss", "sass", "less",
        "styl", "js", "mjs", "cjs", "jsx", "ts", "mts", "cts", "tsx", "coffee", "cs", "csx", "vb", "fs", "fsx",
        "fsi", "java", "kt", "kts", "scala", "sc", "groovy", "gradle", "clj", "cljs", "cljc", "edn", "c", "h", "cc",
        "cpp", "cxx", "hh", "hpp", "hxx", "inl", "ipp", "m", "mm", "swift", "go", "rs", "zig", "nim", "d", "dart",
        "lua", "luau", "py", "pyw", "pyi", "rb", "rake", "gemspec", "pl", "pm", "pod", "r", "rmd", "jl", "ex", "exs",
        "erl", "hrl", "hs", "lhs", "elm", "ml", "mli", "re", "rei", "sql", "psql", "pgsql", "graphql", "gql",
        "proto", "thrift", "prisma", "sh", "bash", "zsh", "fish", "ksh", "csh", "tcsh", "ps1", "psm1", "psd1", "bat",
        "cmd", "vbs", "awk", "sed", "mk", "mak", "cmake", "ninja", "gn", "gni", "bzl", "bazel", "nix", "tf",
        "tfvars", "hcl", "dockerfile", "containerfile", "asm", "nasm", "s", "v", "sv", "svh", "vhd", "vhdl", "tcl",
        "patch", "diff", "srt", "vtt", "ass", "ssa", "po", "pot", "strings", "ics", "vcf", "eml", "mbox", "nfo",
        "rtf", "http", "rest", "lock", "sum", "mod", "pem", "crt", "cer", "csr", "pub", "asc", "reg", "inf", "iss",
        "nsi", "url", "desktop", "service");

    private static readonly FrozenSet<string> Names = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "makefile", "gnumakefile", "dockerfile", "containerfile", "jenkinsfile", "vagrantfile", "gemfile",
        "rakefile", "procfile", "brewfile", "podfile", "license", "licence", "copying", "notice", "readme",
        "changelog", "changes", "authors", "contributors", "codeowners", "todo", ".gitignore", ".gitattributes",
        ".gitmodules", ".gitconfig", ".editorconfig", ".env", ".npmrc", ".nvmrc", ".bashrc", ".bash_profile",
        ".zshrc", ".zprofile", ".profile", ".vimrc", ".inputrc", ".dockerignore", ".prettierrc", ".eslintrc",
        ".babelrc", ".stylelintrc", ".htaccess");

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> ExtensionLookup =
        Extensions.GetAlternateLookup<ReadOnlySpan<char>>();

    private static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> NameLookup =
        Names.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>Whether <paramref name="fileName"/> is a known text file by its whole name or its extension.</summary>
    /// <param name="fileName">The name, without its folder.</param>
    public static bool Contains(ReadOnlySpan<char> fileName)
    {
        if (NameLookup.Contains(fileName))
        {
            return true;
        }

        int dot = fileName.LastIndexOf('.');
        return dot >= 0 && dot < fileName.Length - 1 && ExtensionLookup.Contains(fileName[(dot + 1)..]);
    }
}
