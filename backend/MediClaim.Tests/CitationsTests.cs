using MediClaim.Application.Chat;

namespace MediClaim.Tests;

public class CitationsTests
{
    [Fact]
    public void Valid_citations_are_kept_and_reported_in_first_cited_order()
    {
        var result = Citations.Validate("Dental is covered after accidents [C2]. Whitening is excluded [C1][C2].", contextCount: 3);

        Assert.Equal(new[] { 2, 1 }, result.CitedPositions);
        Assert.Empty(result.InvalidLabels);
        Assert.Equal("Dental is covered after accidents [C2]. Whitening is excluded [C1][C2].", result.Answer);
    }

    [Fact]
    public void Labels_outside_the_retrieved_set_are_removed()
    {
        var result = Citations.Validate("The limit is EUR 150 [C7]. Imaging needs justification [C1].", contextCount: 2);

        Assert.Equal(new[] { 1 }, result.CitedPositions);
        Assert.Equal(new[] { "[C7]" }, result.InvalidLabels);
        Assert.Equal("The limit is EUR 150. Imaging needs justification [C1].", result.Answer);
    }

    [Fact]
    public void An_answer_without_citations_cites_nothing()
    {
        var result = Citations.Validate("I could not find that in the document.", contextCount: 3);

        Assert.Empty(result.CitedPositions);
        Assert.Equal("I could not find that in the document.", result.Answer);
    }

    [Fact]
    public void C0_is_not_a_valid_label()
    {
        Assert.Equal(new[] { "[C0]" }, Citations.Validate("x [C0]", contextCount: 2).InvalidLabels);
    }
}
