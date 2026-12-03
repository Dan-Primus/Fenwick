using System.Text;
using Fenwick.Api.Domain;
using Fenwick.Api.Inference;

namespace Fenwick.Api.World;

/// <summary>One prior exchange. Speaker "player" maps to a user message; anything else to assistant.</summary>
public sealed record ConversationTurn(string Speaker, string Text);

/// <summary>Everything prompt assembly composes a message list from.</summary>
public sealed record PromptContext(
    ContentRating Rating,
    Character Character,
    IReadOnlyList<ConversationTurn> RecentTurns,
    string PlayerInput,
    string? SceneDescription = null,
    string? MemoryDigest = null,
    IReadOnlyList<string>? Beliefs = null,
    IReadOnlyList<HeardRumor>? Hearsay = null);

/// <summary>A belief a character picked up secondhand through gossip (SCRUM-11), and who passed it on.</summary>
public sealed record HeardRumor(string FromName, string Content);

/// <summary>Speaker label used to tag the player's turns in persisted memory.</summary>
public static class Speakers
{
    public const string Player = "player";
}

/// <summary>
/// Server-side prompt assembly (§4.4). Composes: rating-locked system block + character block
/// (locked description + memory digest) + recent turns + player input. Deterministic and unit-
/// tested; no client string reaches the model except as the final user message.
/// </summary>
public sealed class PromptAssembler
{
    public IReadOnlyList<ChatMessage> Assemble(PromptContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var system = new StringBuilder();
        system.AppendLine(RatingSystemPrompts.For(context.Rating));
        system.AppendLine();
        system.AppendLine($"You are {context.Character.Name}.");
        system.AppendLine(context.Character.LockedDescription);

        // Prefer the session-scoped digest; fall back to any digest on the character row itself.
        var memoryDigest = !string.IsNullOrWhiteSpace(context.MemoryDigest)
            ? context.MemoryDigest
            : context.Character.MemoryDigest;

        if (!string.IsNullOrWhiteSpace(memoryDigest))
        {
            system.AppendLine();
            system.AppendLine("What you remember so far:");
            system.AppendLine(memoryDigest);
        }

        if (!string.IsNullOrWhiteSpace(context.SceneDescription))
        {
            system.AppendLine();
            system.AppendLine("Scene (deterministic — treat as true):");
            system.AppendLine(context.SceneDescription);
        }

        // Beliefs the player has told this character (SCRUM-9). Held beliefs, possibly false — treat them
        // as things you have heard and believe, not as narration you can attribute to anyone else.
        if (context.Beliefs is { Count: > 0 })
        {
            system.AppendLine();
            system.AppendLine("What you have been told and now believe:");
            foreach (var belief in context.Beliefs)
            {
                system.AppendLine($"- {belief}");
            }
        }

        // Hearsay picked up through town gossip (SCRUM-11). Framed as secondhand — the character heard it
        // from someone, may have it garbled, and should attribute it ("Mabel was saying…") rather than
        // treat it as something they witnessed or that is plainly true.
        if (context.Hearsay is { Count: > 0 })
        {
            system.AppendLine();
            system.AppendLine("Things you have heard around town (secondhand — you were not there, and the details may be off):");
            foreach (var rumor in context.Hearsay)
            {
                system.AppendLine($"- {rumor.FromName} told you: {rumor.Content}");
            }
        }

        system.AppendLine();
        system.Append("Stay in character. Reply with one or two short, natural sentences.");

        var messages = new List<ChatMessage> { new(ChatRole.System, system.ToString()) };

        // Recent turns are provided oldest-first and become proper user/assistant messages.
        foreach (var turn in context.RecentTurns)
        {
            var role = turn.Speaker == Speakers.Player ? ChatRole.User : ChatRole.Assistant;
            messages.Add(new ChatMessage(role, turn.Text));
        }

        messages.Add(new ChatMessage(ChatRole.User, context.PlayerInput));
        return messages;
    }
}
