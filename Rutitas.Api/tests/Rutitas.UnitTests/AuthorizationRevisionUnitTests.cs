using MongoDB.Bson;
using Rutitas.Domain.Entities;
using Rutitas.Infrastructure.Repositories;
using Xunit;

namespace Rutitas.UnitTests;
public sealed class AuthorizationRevisionUnitTests
{
    private static BsonDocument Row() => new() { { "_id", ObjectId.GenerateNewId().ToString() }, { "Status", "active" }, { "SessionVersion", new BsonInt64(1) } };
    [Fact] public void NegativeAndOverflowRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AuthorizationRevision(-1));
        Assert.Throws<OverflowException>(() => new AuthorizationRevision(long.MaxValue).Next());
        Assert.Equal(long.MaxValue, new AuthorizationRevision(long.MaxValue - 1).Next().Value);
    }
    [Fact] public void MissingIsDistinctFromExplicitZero()
    {
        var row = Row(); var missing = IsolatedAuthorizationRevisionStore.Decode(row);
        Assert.True(missing.LegacyMissing); Assert.Equal(0L, missing.Revision.Value);
        row.Add("AuthorizationRevision", new BsonInt64(0));
        var zero = IsolatedAuthorizationRevisionStore.Decode(row);
        Assert.False(zero.LegacyMissing); Assert.Equal(0L, zero.Revision.Value);
    }
    [Theory]
    [InlineData("null")][InlineData("int32")][InlineData("double")][InlineData("string")][InlineData("array")][InlineData("negative")][InlineData("decimal")][InlineData("bool")]
    public void InvalidPersistedRevisionRejected(string kind)
    {
        BsonValue value = kind switch
        {
            "null" => BsonNull.Value, "int32" => new BsonInt32(0), "double" => new BsonDouble(0),
            "string" => new BsonString("0"), "array" => new BsonArray { new BsonInt64(0) },
            "negative" => new BsonInt64(-1), "decimal" => new BsonDecimal128(new Decimal128(0)), _ => BsonBoolean.False
        };
        var row = Row(); row.Add("AuthorizationRevision", value);
        Assert.Throws<InvalidOperationException>(() => IsolatedAuthorizationRevisionStore.Decode(row));
    }
    [Fact] public void SessionMetadataCannotBeCoerced()
    {
        var row = Row(); row["SessionVersion"] = new BsonInt32(1);
        Assert.Throws<InvalidOperationException>(() => IsolatedAuthorizationRevisionStore.Decode(row));
        row["SessionVersion"] = new BsonInt64(1); row["Status"] = BsonNull.Value;
        Assert.Throws<InvalidOperationException>(() => IsolatedAuthorizationRevisionStore.Decode(row));
    }
    [Fact] public void RevisionAndSessionAreSeparate()
    {
        var row = Row(); row["SessionVersion"] = new BsonInt64(19); row["AuthorizationRevision"] = new BsonInt64(8);
        var s = IsolatedAuthorizationRevisionStore.Decode(row);
        Assert.Equal(19L, s.SessionVersion); Assert.Equal(9L, s.Revision.Next().Value);
    }
    [Theory]
    [InlineData("objectId")][InlineData("malformed")][InlineData("null")]
    public void NonCanonicalStoredIdentityRejected(string kind)
    {
        var row = Row();
        row["_id"] = kind switch
        {
            "objectId" => new BsonObjectId(ObjectId.GenerateNewId()),
            "malformed" => new BsonString("invalid"),
            _ => BsonNull.Value
        };
        Assert.Throws<InvalidOperationException>(() => IsolatedAuthorizationRevisionStore.Decode(row));
    }
    [Fact] public void StoredStringIdentityPreservedExactly()
    {
        var row = Row();
        row["_id"] = "ABCDEF0123456789ABCDEF01";
        Assert.Equal("ABCDEF0123456789ABCDEF01", IsolatedAuthorizationRevisionStore.Decode(row).UserId);
    }
}
