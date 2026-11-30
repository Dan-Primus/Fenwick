namespace Fenwick.Api.World;

/// <summary>
/// Thrown when a turn targets a character that may not be interacted with in this session — a
/// location, a reference-only character, or one outside the session's rating window. It is a hard
/// stop enforced server-side (defense in depth): the characters listing already hides these, but the
/// turn endpoint never trusts the client to have done so.
/// </summary>
public sealed class CharacterUnavailableException(string message) : Exception(message);
