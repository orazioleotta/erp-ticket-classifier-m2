using System.Text.Json;
using Xunit;

namespace ErpTicketClassifier.Tests;

public sealed class TicketClassificationParserTests
{
    private readonly TicketClassificationParser _parser = new();

    [Theory]
    [InlineData("Billing", "High", TicketCategory.Billing, TicketPriority.High)]
    [InlineData("FATTURAZIONE", "HIGH", TicketCategory.Billing, TicketPriority.High)]
    [InlineData("Access", "Critical", TicketCategory.Access, TicketPriority.Critical)]
    [InlineData("Sales", "Medium", TicketCategory.Sales, TicketPriority.Medium)]
    [InlineData("Purchasing", "Low", TicketCategory.Purchasing, TicketPriority.Low)]
    [InlineData("Inventory", "High", TicketCategory.Inventory, TicketPriority.High)]
    [InlineData("Accounting", "Medium", TicketCategory.Accounting, TicketPriority.Medium)]
    [InlineData("Reporting", "Medium", TicketCategory.Reporting, TicketPriority.Medium)]
    [InlineData("Integration", "High", TicketCategory.Integration, TicketPriority.High)]
    [InlineData("FeatureRequest", "Low", TicketCategory.FeatureRequest, TicketPriority.Low)]
    [InlineData("Other", "Low", TicketCategory.Other, TicketPriority.Low)]
    public void Parse_KnownWireValues_MapsClassification(
        string category, string priority, TicketCategory expectedCategory, TicketPriority expectedPriority)
    {
        var json = JsonSerializer.Serialize(new { category, priority, requiresHumanReview = false });

        var result = Assert.IsType<TicketClassificationResult.Classified>(_parser.Parse(json));
        Assert.Equal(new TicketClassification(expectedCategory, expectedPriority, false), result.Classification);
    }

    [Theory]
    [InlineData("ASTROLOGIA", "Low")]
    [InlineData("other", "Low")]
    [InlineData("Billing", "low")]
    public void Parse_UnknownOrWrongCaseWireValues_ReturnsInvalidModelResponse(string category, string priority)
    {
        var json = JsonSerializer.Serialize(new { category, priority, requiresHumanReview = false });

        Assert.IsType<TicketClassificationResult.InvalidModelResponse>(_parser.Parse(json));
    }

    [Theory]
    [InlineData(true, """{"category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":true}""")]
    [InlineData(false, """{"category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":false}""")]
    public void Parse_ValidJson_ReturnsExpectedClassification(bool expectedReview, string json)
    {
        var result = Assert.IsType<TicketClassificationResult.Classified>(_parser.Parse(json));
        Assert.Equal(TicketCategory.Billing, result.Classification.Category);
        Assert.Equal(TicketPriority.High, result.Classification.Priority);
        Assert.Equal(expectedReview, result.Classification.RequiresHumanReview);
    }

    [Theory]
    [InlineData("""{"category":"FATTURAZIONE","priority":"HIGH"}""")]
    [InlineData("""{"category":"FATTURAZIONE","category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":false}""")]
    [InlineData("""{"category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":false,"confidence":0.95}""")]
    [InlineData("""{"category":"ASTROLOGIA","priority":"HIGH","requiresHumanReview":false}""")]
    [InlineData("""{"category":"FATTURAZIONE","priority":"LOW","requiresHumanReview":false}""")]
    [InlineData("""{"category":"FATTURAZIONE","priority":1,"requiresHumanReview":false}""")]
    [InlineData("""{"category":"FATTURAZIONE","priority":"HIGH","requiresHumanReview":"false"}""")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Parse_InvalidJson_ReturnsInvalidModelResponse(string? json)
    {
        Assert.IsType<TicketClassificationResult.InvalidModelResponse>(_parser.Parse(json));
    }
}
