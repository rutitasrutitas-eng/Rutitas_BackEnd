using System.Runtime.CompilerServices;
using Rutitas.Infrastructure.Repositories;

internal static class ExperimentalUserBsonBootstrap
{
    #pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Initialize() => UserBsonMapping.EnsureRegistered();
    #pragma warning restore CA2255
}