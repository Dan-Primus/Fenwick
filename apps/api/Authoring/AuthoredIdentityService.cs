using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Rating;
using Fenwick.Api.World;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Authoring;

/// <summary>Thrown when an authored-adult-identity request violates a guard. Maps to 4xx, never 5xx.</summary>
public sealed class AuthoredIdentityException(string message) : Exception(message);

/// <summary>
/// Creates a deliberately authored adult identity for a canonical minor (SCRUM-6). This is the single,
/// audited place where a minor is "carried forward" into adulthood — and it never does so by mutating
/// the minor. It creates a <em>new</em> adult <see cref="Character"/> with its own author-supplied
/// locked description and an adult birthday, derives its rating rules through the ordinary pipeline, and
/// records an audit-only <see cref="AuthoredIdentity"/> link.
///
/// Safety invariants enforced here (server-side, never client-trusted):
/// <list type="bullet">
///   <item>The source must be a canonical minor (<see cref="Character.OriginatesAsMinor"/>). You cannot
///   author an adult identity from an adult or a location.</item>
///   <item>The origin row is never modified: it stays reference-only forever. Nothing here can make it
///   renderable, voiceable, or interactable.</item>
///   <item>The new identity is forced to <c>OriginatesAsMinor = false</c> and an adult birthday, so it
///   clears the gate as a genuine adult; a minor age is rejected outright.</item>
///   <item>The author must supply a fresh adult description — the minor's own text is rejected.</item>
///   <item>At most one authored adult identity per origin minor.</item>
/// </list>
/// </summary>
public sealed class AuthoredIdentityService(FenwickDbContext db)
{
    public async Task<Character> CreateAdultIdentityAsync(
        Guid originCharacterId,
        string name,
        string lockedDescription,
        int age,
        string? note,
        string? authoredByUserId,
        CancellationToken cancellationToken = default)
    {
        var origin = await db.Characters
            .Include(c => c.RatingRules)
            .FirstOrDefaultAsync(c => c.CharacterId == originCharacterId, cancellationToken)
            ?? throw new KeyNotFoundException($"Character {originCharacterId} not found.");

        // Only a canonical minor may be carried forward into an authored adult identity.
        if (origin.CharacterType != CharacterType.Npc || !origin.OriginatesAsMinor)
        {
            throw new AuthoredIdentityException(
                "Only a canonical minor character can be given an authored adult identity.");
        }

        // The new identity must be a deliberately authored adult, with its own text.
        if (age < RatingRuleDeriver.AdultAge)
        {
            throw new AuthoredIdentityException(
                $"An authored adult identity must be at least {RatingRuleDeriver.AdultAge} years old.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new AuthoredIdentityException("An authored adult identity requires a name.");
        }

        if (string.IsNullOrWhiteSpace(lockedDescription))
        {
            throw new AuthoredIdentityException("An authored adult identity requires its own locked description.");
        }

        if (string.Equals(lockedDescription.Trim(), origin.LockedDescription.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new AuthoredIdentityException(
                "The adult identity must have its own description, not the minor's.");
        }

        // One authored adult identity per origin minor.
        if (await db.AuthoredIdentities.AnyAsync(a => a.OriginCharacterId == originCharacterId, cancellationToken))
        {
            throw new AuthoredIdentityException("This character already has an authored adult identity.");
        }

        var now = DateTimeOffset.UtcNow;
        var adult = new Character
        {
            CharacterId = Guid.NewGuid(),
            Name = name.Trim(),
            CharacterType = CharacterType.Npc,
            LockedDescription = lockedDescription.Trim(),
            Birthday = WorldCalendar.BirthdayForAge(age),
            OriginatesAsMinor = false, // forced — a distinct adult identity, never the minor itself
            CreatedAt = now,
            UpdatedAt = now
        };

        // Derive rules through the ordinary pipeline: a known adult that does not originate as a minor
        // becomes interactable. The origin's own rules are untouched.
        RatingRuleDeriver.Apply(adult);

        db.Characters.Add(adult);
        db.AuthoredIdentities.Add(new AuthoredIdentity
        {
            AuthoredIdentityId = Guid.NewGuid(),
            OriginCharacterId = origin.CharacterId,
            AdultCharacterId = adult.CharacterId,
            AuthoredByUserId = authoredByUserId,
            Note = note,
            CreatedAt = now
        });

        await db.SaveChangesAsync(cancellationToken);
        return adult;
    }
}
