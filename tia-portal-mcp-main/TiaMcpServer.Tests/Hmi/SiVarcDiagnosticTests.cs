using TiaMcpServer.Contracts.Hmi;
using Xunit;

namespace TiaMcpServer.Tests.Hmi;

public class SiVarcDiagnosticTests
{
    [Fact]
    public void DiagnosticResultDefaultsToUnmodifiedProject()
    {
        var result = new SiVarcDiagnosticInfo();
        Assert.False(result.ProjectWasModified);
        Assert.False(result.Assembly.Found);
        Assert.Empty(result.Types);
        Assert.Empty(result.SearchDirectories);
    }

    [Fact]
    public void DiagnosticTypesExposeDeterministicCollections()
    {
        var type = new SiVarcTypeInfo { TypeName = "Example.Type", AssemblyName = "Example" };
        type.EnumValues.Add("Press");
        Assert.Equal("Example.Type", type.TypeName);
        Assert.Equal(new[] { "Press" }, type.EnumValues);
    }
}