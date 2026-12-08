using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Cost of one chat message on the cost dashboards (tutoria-worker message_cost mirrors it).</summary>
public class MessageCostTests
{
    private static readonly Dictionary<string, AIModel> Models = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gpt-6-luna"] = new AIModel { ModelName = "gpt-6-luna", DisplayName = "Luna", Provider = "openai", InputCostPer1M = 1.00m, OutputCostPer1M = 4.00m },
    };

    [Fact]
    public void RealSplit_PricesCachedInputAtATenth()
    {
        var msg = new ChatMessageDto { ModelUsed = "GPT-6-Luna", InputTokens = 1_000_000, CachedTokens = 800_000, OutputTokens = 100_000 };
        Assert.Equal(0.68, AnalyticsService.CalculateMessageCost(msg, Models), 6);
    }

    [Fact]
    public void OldRows_UseTheRatioOnTheTotal()
    {
        var msg = new ChatMessageDto { ModelUsed = "gpt-6-luna", TokenCount = 1_000_000 };
        Assert.Equal(3.25, AnalyticsService.CalculateMessageCost(msg, Models), 6);
    }

    [Fact]
    public void UnknownModelOrNoTokens_CostNothing()
    {
        Assert.Equal(0, AnalyticsService.CalculateMessageCost(new ChatMessageDto { ModelUsed = "openai", TokenCount = 500 }, Models));
        Assert.Equal(0, AnalyticsService.CalculateMessageCost(new ChatMessageDto { ModelUsed = "gpt-6-luna" }, Models));
    }
}

public class CostVisibilityTests
{
    [Theory]
    [InlineData("super_admin", true)]
    [InlineData("manager", false)]
    [InlineData("platform_coordinator", false)]
    [InlineData("tutor", false)]
    [InlineData("professor", false)]
    public void OnlySuperAdminsSeeCosts(string role, bool sees) => Assert.Equal(sees, AnalyticsService.CanSeeCosts(role));
}
