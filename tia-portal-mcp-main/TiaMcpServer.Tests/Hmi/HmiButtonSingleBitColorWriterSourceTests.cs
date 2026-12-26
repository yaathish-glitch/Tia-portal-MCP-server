using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Hmi;

public sealed class HmiButtonSingleBitColorWriterSourceTests
{
    [Fact]
    public void SingleBitColorWriterValidatesRuntimeColorValuesRatherThanDeclaredPropertyType()
    {
        var path = Path.Combine(RepositoryFiles.Root,
            "TiaMcpServer.OpennessWorker", "Openness", "Hmi", "HmiScreenWriter.cs");
        var source = File.ReadAllText(path);
        var start = source.IndexOf("public static HmiWriteOutcomeInfo UpdateButtonSingleBitColors", StringComparison.Ordinal);
        Assert.True(start >= 0, "Dedicated SingleBit color writer was not found.");
        var end = source.IndexOf("public static HmiWriteOutcomeInfo UpdateItem", start, StringComparison.Ordinal);
        Assert.True(end > start, "Could not isolate the dedicated SingleBit color writer.");
        var method = source[start..end];

        Assert.Contains("offValue.CanWrite != true", method, StringComparison.Ordinal);
        Assert.Contains("onValue.CanWrite != true", method, StringComparison.Ordinal);
        Assert.Contains("is not Color originalOff", method, StringComparison.Ordinal);
        Assert.Contains("is not Color originalOn", method, StringComparison.Ordinal);
        Assert.DoesNotContain("PropertyType != typeof(Color)", method, StringComparison.Ordinal);
    }
}
