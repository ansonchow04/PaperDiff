namespace PaperDiff.Tests;

internal static class TestPaths
{
    public static string Data(string fileName)
    {
        var direct = Path.Combine(AppContext.BaseDirectory, "TestData", fileName);
        if (File.Exists(direct))
            return direct;
        var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TestData", fileName));
        return repo;
    }

    public static string PaperOld => Data("paper_old.docx");
    public static string PaperNew => Data("paper_new.docx");
}
