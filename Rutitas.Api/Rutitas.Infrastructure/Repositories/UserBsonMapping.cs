using System.Runtime.CompilerServices;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

// Single registration for the experimental branch. No database writes or migrations.
public static class UserBsonMapping
{
    static UserBsonMapping()
    {
        if (!BsonClassMap.TryRegisterClassMap<User>(cm =>
        {
            cm.AutoMap();
            cm.MapMember(x => x.AuthorizationRevision)
                .SetElementName("AuthorizationRevision")
                .SetSerializer(new StrictRevisionSerializer())
                .SetDefaultValue(0L)
                .SetIgnoreIfDefault(false);
        }))
            throw new InvalidOperationException("User BSON mapping was registered before the central mapping.");
    }

    public static void EnsureRegistered() { }

    // Register before any repository in this assembly can resolve a User serializer.
    #pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Initialize() => EnsureRegistered();
    #pragma warning restore CA2255

    private sealed class StrictRevisionSerializer : SerializerBase<long>
    {
        public override long Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
        {
            if (context.Reader.GetCurrentBsonType() != BsonType.Int64)
                throw new FormatException("Revision must be BSON Int64.");
            var value = context.Reader.ReadInt64();
            if (value < 0) throw new FormatException("Revision must be nonnegative.");
            return value;
        }
        public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, long value)
        {
            if (value < 0) throw new FormatException("Revision must be nonnegative.");
            context.Writer.WriteInt64(value);
        }
    }
}