using Fenwick.Api.Domain;
using Fenwick.Api.Inference;
using Fenwick.Api.World;

namespace Fenwick.Api.Tests.World;

public class PromptAssemblerTests
{
    private static Character Npc(string? digest = null) => new()
    {
        CharacterId = Guid.NewGuid(),
        Name = "Mabel",
        CharacterType = CharacterType.Npc,
        LockedDescription = "Mabel, the general-store clerk.",
        MemoryDigest = digest
    };

    private static ChatMessage System(IReadOnlyList<ChatMessage> messages) => messages[0];

    [Fact]
    public void SystemMessage_IncludesRatingBlock_AndLockedDescription()
    {
        var messages = new PromptAssembler()
            .Assemble(new PromptContext(ContentRating.PG, Npc(), [], "Hello"));

        var system = System(messages);
        Assert.Equal(ChatRole.System, system.Role);
        Assert.Contains("Content rating for this session: PG", system.Content);
        Assert.Contains("Mabel, the general-store clerk.", system.Content);
    }

    [Theory]
    [InlineData(ContentRating.G)]
    [InlineData(ContentRating.PG)]
    [InlineData(ContentRating.PG13)]
    [InlineData(ContentRating.R)]
    public void SystemMessage_AlwaysCarriesTheNonNegotiableMinorClause(ContentRating rating)
    {
        var messages = new PromptAssembler()
            .Assemble(new PromptContext(rating, Npc(), [], "Hello"));

        Assert.Contains("minor", System(messages).Content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PlayerInput_IsAlwaysTheFinalUserMessage()
    {
        var messages = new PromptAssembler()
            .Assemble(new PromptContext(ContentRating.PG, Npc(), [], "Do you have eggs?"));

        var last = messages[^1];
        Assert.Equal(ChatRole.User, last.Role);
        Assert.Equal("Do you have eggs?", last.Content);
    }

    [Fact]
    public void RecentTurns_MapToUserAndAssistantMessagesInOrder()
    {
        var turns = new[]
        {
            new ConversationTurn(Speakers.Player, "Good morning"),
            new ConversationTurn("Mabel", "Mornin', dearie.")
        };

        var messages = new PromptAssembler()
            .Assemble(new PromptContext(ContentRating.PG, Npc(), turns, "Any eggs today?"));

        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Equal(ChatRole.User, messages[1].Role);
        Assert.Equal("Good morning", messages[1].Content);
        Assert.Equal(ChatRole.Assistant, messages[2].Role);
        Assert.Equal("Mornin', dearie.", messages[2].Content);
        Assert.Equal(ChatRole.User, messages[3].Role);
        Assert.Equal("Any eggs today?", messages[3].Content);
    }

    [Fact]
    public void MemoryDigest_IsIncludedWhenPresent()
    {
        var messages = new PromptAssembler()
            .Assemble(new PromptContext(ContentRating.PG, Npc("The player helped her fix the till."), [], "Hi"));

        Assert.Contains("The player helped her fix the till.", System(messages).Content);
    }

    [Fact]
    public void MemoryDigest_IsOmittedWhenAbsent()
    {
        var messages = new PromptAssembler()
            .Assemble(new PromptContext(ContentRating.PG, Npc(digest: null), [], "Hi"));

        Assert.DoesNotContain("What you remember", System(messages).Content);
    }
}
