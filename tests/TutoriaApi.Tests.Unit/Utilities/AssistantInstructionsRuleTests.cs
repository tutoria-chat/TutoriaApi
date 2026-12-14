using TutoriaApi.Core.Utilities;
using Xunit;

namespace TutoriaApi.Tests.Unit.Utilities;

public class AssistantInstructionsRuleTests
{
    private const string BuiltIn = "built-in default";

    [Fact]
    public void Effective_ModuleHasText_UsesModule()
    {
        Assert.Equal("Módulo", AssistantInstructionsRule.Effective("Módulo", "Curso", BuiltIn));
        Assert.Equal(AssistantInstructionsSource.Module, AssistantInstructionsRule.SourceOf("Módulo", "Curso"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void Effective_ModuleBlank_UsesCourse(string? module)
    {
        Assert.Equal("Curso", AssistantInstructionsRule.Effective(module, "Curso", BuiltIn));
        Assert.Equal(AssistantInstructionsSource.Course, AssistantInstructionsRule.SourceOf(module, "Curso"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", " \n ")]
    public void Effective_BothBlank_UsesBuiltInDefault(string? module, string? course)
    {
        Assert.Equal(BuiltIn, AssistantInstructionsRule.Effective(module, course, BuiltIn));
        Assert.Equal(AssistantInstructionsSource.BuiltIn, AssistantInstructionsRule.SourceOf(module, course));
    }

    [Fact]
    public void Effective_ModuleText_ReturnedAsStored()
    {
        Assert.Equal("  com espaços  ", AssistantInstructionsRule.Effective("  com espaços  ", null, BuiltIn));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("x", false)]
    public void UsesCourseDefault_OnlyWhenModuleBlank(string? module, bool expected)
    {
        Assert.Equal(expected, AssistantInstructionsRule.UsesCourseDefault(module));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  texto  ", "texto")]
    public void Normalize_TrimsAndTurnsBlankIntoNull(string? input, string? expected)
    {
        Assert.Equal(expected, AssistantInstructionsRule.Normalize(input));
    }
}
