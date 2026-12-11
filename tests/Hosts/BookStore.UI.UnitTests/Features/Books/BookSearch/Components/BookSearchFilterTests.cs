namespace BookStore.UI.UnitTests.Features.Books.BookSearch.Components;

public sealed class BookSearchFilterTests : BunitTestContext
{
    [Fact]
    public void Render_WhenAuthorsIncludeLongName_ShouldRenderFullNamesAndSelectedAuthor()
    {
        // Arrange
        const string expectedLongName = "The Culinary Institute of America";
        const int selectedAuthorId = 1;
        const int authorCount = 15;
        var expectedAuthors = Enumerable.Range(selectedAuthorId, authorCount)
            .Select(id => new AuthorDto { Id = id, Name = id == selectedAuthorId ? expectedLongName : $"Author {id}" })
            .ToArray();
        var apiClient = Substitute.For<IBookStoreApiClient>();
        apiClient.GetSearchFiltersAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Success(new BookSearchFiltersDto { Authors = expectedAuthors }));
        Services.AddSingleton(apiClient);
        Services.AddSingleton<NotificationService>();

        // Act
        var sut = RenderComponent<BookSearchFilter>(parameters => parameters
            .Add(component => component.Filter, new BookSearchParameters { AuthorIds = [selectedAuthorId] }));

        // Assert
        foreach (var expected in expectedAuthors)
        {
            sut.Find($"label[for=author-{expected.Id}]").TextContent.Trim().Should().Be(expected.Name);
            sut.Find($"#author-{expected.Id}").HasAttribute("checked").Should().Be(expected.Id == selectedAuthorId);
        }
    }
}
