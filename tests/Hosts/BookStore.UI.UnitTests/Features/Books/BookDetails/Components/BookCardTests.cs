namespace BookStore.UI.UnitTests.Features.Books.BookDetails.Components;

public sealed class BookCardTests : BunitTestContext
{
    [Theory]
    [InlineData(1, "First book", false)]
    [InlineData(42, "Another book", true)]
    public void BookCard_ShouldRenderOneNativeDetailsLink(int id, string title, bool hasPromotion)
    {
        // Arrange
        var book = new BookSummaryDto
        {
            Id = id,
            Title = title,
            Authors = [],
            Tags = [],
            Promotion = hasPromotion ? new PriceOfferDto { Text = "Sale", NewPrice = 5 } : null
        };

        // Act
        var sut = RenderComponent<BookCard>(parameters => parameters.Add(component => component.Book, book));

        // Assert
        var link = sut.FindAll("a").Should().ContainSingle().Subject;
        link.GetAttribute("href").Should().Be($"/books/{id}");
        link.GetAttribute("aria-label").Should().Be($"View details for {title}");
        link.TextContent.Should().Contain("Details");
        link.Attributes.Select(attribute => attribute.Name).Should().NotContain(name => name.Contains("onclick"));
        sut.FindAll("button").Should().BeEmpty();
    }
}
