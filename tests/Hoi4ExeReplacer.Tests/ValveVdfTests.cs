using Hoi4ExeReplacer.Core;

namespace Hoi4ExeReplacer.Tests;

public class ValveVdfTests
{
    [Fact]
    public void Parse_NewLibraryFoldersFormat_ExtractsPathsAndUnescapes()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0"
                {
                    "path"        "D:\\Steam"
                    "label"       ""
                    "apps"
                    {
                        "394360"    "6810827743"
                    }
                }
                "1"
                {
                    "path"        "E:\\Games\\SteamLibrary"
                    "apps"
                    {
                    }
                }
            }
            """;

        VdfNode? root = ValveVdf.Parse(vdf);
        VdfNode? node = ValveVdf.FindLibraryFoldersNode(root);
        IReadOnlyList<string> paths = ValveVdf.ExtractLibraryPaths(node);

        Assert.Equal(new[] { @"D:\Steam", @"E:\Games\SteamLibrary" }, paths);
    }

    [Fact]
    public void Parse_OldLibraryFoldersFormat_IgnoresMetadataKeys()
    {
        const string vdf = """
            "libraryfolders"
            {
                "TimeNextStatsReport" "1700000000"
                "ContentStatsID" "-1234567890"
                "1" "D:\\SteamLibrary"
                "2" "E:/SteamLibrary"
            }
            """;

        VdfNode? root = ValveVdf.Parse(vdf);
        IReadOnlyList<string> paths = ValveVdf.ExtractLibraryPaths(ValveVdf.FindLibraryFoldersNode(root));

        Assert.Equal(new[] { @"D:\SteamLibrary", "E:/SteamLibrary" }, paths);
    }

    [Fact]
    public void FindLibraryFoldersNode_LocatesNestedNodeInConfigVdf()
    {
        const string vdf = """
            "InstallConfigStore"
            {
                "Software"
                {
                    "Valve"
                    {
                        "Steam"
                        {
                            "libraryfolders"
                            {
                                "1" "F:\\SteamLibrary"
                            }
                        }
                    }
                }
            }
            """;

        VdfNode? root = ValveVdf.Parse(vdf);
        VdfNode? node = ValveVdf.FindLibraryFoldersNode(root);
        IReadOnlyList<string> paths = ValveVdf.ExtractLibraryPaths(node);

        Assert.NotNull(node);
        Assert.Equal(new[] { @"F:\SteamLibrary" }, paths);
    }

    [Fact]
    public void Parse_HandlesBomCommentsAndEscapedQuotes()
    {
        const string vdf = "\uFEFF// 注释\n\"libraryfolders\"\n{\n  // 另一个注释\n  \"0\" { \"path\" \"D:\\\\Steam \\\"Lib\\\"\" }\n}\n";

        VdfNode? root = ValveVdf.Parse(vdf);
        IReadOnlyList<string> paths = ValveVdf.ExtractLibraryPaths(ValveVdf.FindLibraryFoldersNode(root));

        Assert.Equal(new[] { @"D:\Steam ""Lib""" }, paths);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Parse_EmptyInput_ReturnsNull(string? text)
    {
        Assert.Null(ValveVdf.Parse(text));
    }

    [Fact]
    public void ExtractLibraryPaths_NullNode_ReturnsEmpty()
    {
        Assert.Empty(ValveVdf.ExtractLibraryPaths(null));
    }
}
