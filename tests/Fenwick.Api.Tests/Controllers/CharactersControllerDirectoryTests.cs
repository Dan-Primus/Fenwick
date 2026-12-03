using Fenwick.Api.Authoring;
using Fenwick.Api.Controllers;
using Fenwick.Api.Data;
using Fenwick.Api.Domain;
using Fenwick.Api.Tests.TestSupport;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fenwick.Api.Tests.Controllers;

/// <summary>The world-wide character directory: complete, read-only, and never leaks a minor's image.</summary>
public class CharactersControllerDirectoryTests
{
    private static async Task<FenwickDbContext> SeededDbAsync()
    {
        var db = new FenwickDbContext(new DbContextOptionsBuilder<FenwickDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        await DevSeed.EnsureDemoWorldAsync(db);
        return db;
    }

    private static CharactersController Controller(FenwickDbContext db) =>
        new(db, TestWorld.AllPresent(db), new AuthoredIdentityService(db));

    private static IReadOnlyList<CharacterProfile> Value(ActionResult<IEnumerable<CharacterProfile>> result) =>
        (result.Value ?? ((OkObjectResult)result.Result!).Value as IEnumerable<CharacterProfile>)!.ToList();

    private static Guid IdOf(FenwickDbContext db, string name) =>
        db.Characters.Single(c => c.Name == name).CharacterId;

    private static void AddApprovedPortrait(FenwickDbContext db, Guid characterId, DateTimeOffset createdAt, Guid? id = null)
    {
        db.ImageAssets.Add(new ImageAsset
        {
            ImageAssetId = id ?? Guid.NewGuid(),
            CharacterId = characterId,
            Source = ImageSource.Generated,
            Status = ImageStatus.Approved,
            FilePath = "approved/x.png",
            CreatedAt = createdAt
        });
    }

    [Fact]
    public async Task Directory_ListsEveryPerson_IncludingReferenceOnly_ButNoLocations()
    {
        var db = await SeededDbAsync();

        var profiles = Value(await Controller(db).Directory(default));
        var names = profiles.Select(p => p.Name).ToList();

        Assert.Contains("Mabel", names);
        Assert.Contains("Alice", names);                       // listed for reference…
        Assert.DoesNotContain("Driftwood Mercantile", names); // …but places are not people
        Assert.Equal(names.OrderBy(n => n).ToList(), names);

        var alice = profiles.Single(p => p.Name == "Alice");
        Assert.True(alice.ReferenceOnly);
        Assert.False(alice.Interactable);

        var mabel = profiles.Single(p => p.Name == "Mabel");
        Assert.True(mabel.Interactable);
        Assert.NotNull(mabel.Age);
    }

    [Fact]
    public async Task Directory_SurfacesTheLatestApprovedPortrait_ForAClearedAdult()
    {
        var db = await SeededDbAsync();
        var mabelId = IdOf(db, "Mabel");
        var latest = Guid.NewGuid();
        AddApprovedPortrait(db, mabelId, DateTimeOffset.UtcNow.AddDays(-2));
        AddApprovedPortrait(db, mabelId, DateTimeOffset.UtcNow, latest);
        db.ImageAssets.Add(new ImageAsset
        {
            ImageAssetId = Guid.NewGuid(), CharacterId = mabelId, Source = ImageSource.Generated,
            Status = ImageStatus.Pending, CreatedAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        await db.SaveChangesAsync();

        var mabel = Value(await Controller(db).Directory(default)).Single(p => p.Name == "Mabel");

        Assert.Equal(latest, mabel.PortraitImageAssetId);
    }

    [Fact]
    public async Task Directory_NeverExposesAPortraitOfAReferenceOnlyMinor_EvenIfOneWereApproved()
    {
        var db = await SeededDbAsync();
        AddApprovedPortrait(db, IdOf(db, "Alice"), DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();

        var alice = Value(await Controller(db).Directory(default)).Single(p => p.Name == "Alice");

        Assert.Null(alice.PortraitImageAssetId);
    }

    [Fact]
    public async Task Directory_ResolvesAffiliationsAndRelationshipsToNames()
    {
        var db = await SeededDbAsync();
        var mabelId = IdOf(db, "Mabel");
        var waltId = IdOf(db, "Walt");
        var storeId = IdOf(db, "Driftwood Mercantile");
        db.Affiliations.Add(new Affiliation
        {
            AffiliationId = Guid.NewGuid(), CharacterId = mabelId, LocationId = storeId, Kind = AffiliationKind.Owner
        });
        db.Relationships.Add(new Relationship
        {
            RelationshipId = Guid.NewGuid(), FromCharacterId = mabelId, ToCharacterId = waltId, Kind = RelationshipKind.Friend
        });
        await db.SaveChangesAsync();

        var mabel = Value(await Controller(db).Directory(default)).Single(p => p.Name == "Mabel");

        var place = Assert.Single(mabel.Affiliations);
        Assert.Equal(AffiliationKind.Owner, place.Kind);
        Assert.Equal("Driftwood Mercantile", place.PlaceName);
        var tie = Assert.Single(mabel.Relationships);
        Assert.Equal(RelationshipKind.Friend, tie.Kind);
        Assert.Equal("Walt", tie.OtherName);
        Assert.Equal(waltId, tie.OtherCharacterId);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("not json", 0)]
    [InlineData("[1,2]", 0)]
    [InlineData("{\"politics\":\"moderate\",\"education\":\"\",\"heritage\":\"Anglo\",\"n\":3}", 2)]
    public void ParseTraits_KeepsOnlyNonEmptyStrings_AndToleratesBadJson(string? json, int expected)
    {
        Assert.Equal(expected, CharactersController.ParseTraits(json).Count);
    }
}
