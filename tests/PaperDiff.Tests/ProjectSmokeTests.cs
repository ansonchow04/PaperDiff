using PaperDiff.Core.Models;

namespace PaperDiff.Tests;

public sealed class ProjectSmokeTests
{
    [Fact]
    public void WordCountHandlesMixedChineseAndEnglish()
    {
        Assert.Equal(3, TextNormalization.CountWords("Hello 中文"));
    }
}
