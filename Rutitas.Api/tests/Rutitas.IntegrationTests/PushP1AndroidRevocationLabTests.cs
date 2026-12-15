using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;
using static Rutitas.IntegrationTests.PushP1LabReplayHttpTests;
using static Rutitas.IntegrationTests.PushP1LabRevocationHttpTests;

namespace Rutitas.IntegrationTests;

public sealed class PushP1AndroidRevocationLabTests
{
    [AndroidRevocationLabFact]
    public async Task KotlinRevocationUsesRealHttpsAndPreservesMongoOwnership()
    {
        var android = Environment.GetEnvironmentVariable("RUTITAS_M08_ANDROID_DIR");
        var task = Environment.GetEnvironmentVariable("RUTITAS_M08_ANDROID_TASK");
        Assert.True(Directory.Exists(android), "Set RUTITAS_M08_ANDROID_DIR to the Android Gradle root.");
        Assert.True(File.Exists(Path.Combine(android!, "gradlew.bat")));
        Assert.NotNull(task);
        Assert.Matches(new Regex(@"\A:app:test[A-Za-z0-9]+UnitTest\z"), task);
        const string connection = "mongodb://127.0.0.1:27018/?directConnection=true&serverSelectionTimeoutMS=3000";
        var databaseName = "rutitas_push_p1_test_" + Guid.NewGuid().ToString("N");
        var mongo = new MongoClient(connection);
        using var certificate = CreateCertificate();
        using var factory = CreateLabHost(connection, databaseName, new SingleDeliveryMailbox(), TimeProvider.System);
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listener => listener.UseHttps(certificate)));
        factory.StartServer();
        var address = factory.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        var url = new UriBuilder(address) { Host = "localhost", Path = "/api/v1/" }.Uri;
        using var a = CreateClient();
        using var b = CreateClient();
        try
        {
            await AuthenticateAsync(a);
            await AuthenticateAsync(b);
            var rows = mongo.GetDatabase(databaseName).GetCollection<BsonDocument>("push_p1_testing_installations");
            var repeated = NewId();
            var stale = NewId();
            var own = NewId();
            var other = NewId();
            var shared = NewId();
            var staleOriginal = Binding(a, stale, "\"current\"");
            var otherOriginal = Binding(a, other, "\"other\"");
            var bOriginal = Binding(b, shared, "\"b\"", revision: 3);
            await rows.InsertManyAsync([Binding(a, repeated, "\"double\""), staleOriginal,
                Binding(a, own, "\"own\""), otherOriginal, bOriginal]);

            var app = new ProcessStartInfo("cmd.exe",
                $"/d /c gradlew.bat {task} --offline --no-daemon --rerun-tasks --tests *.A08PushRevocationLabHttpTest")
            {
                WorkingDirectory = android!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            app.Environment["RUTITAS_M08_ANDROID_HTTP"] = "1";
            app.Environment["RUTITAS_M08_URL"] = url.AbsoluteUri;
            app.Environment["RUTITAS_M08_CERT"] = Convert.ToBase64String(certificate.RawData);
            app.Environment["RUTITAS_M08_JWT_A"] = a.DefaultRequestHeaders.Authorization!.Parameter!;
            app.Environment["RUTITAS_M08_DOUBLE"] = repeated;
            app.Environment["RUTITAS_M08_STALE"] = stale;
            app.Environment["RUTITAS_M08_OWN"] = own;
            app.Environment["RUTITAS_M08_SHARED"] = shared;
            using var process = Process.Start(app)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(12));
            try { await process.WaitForExitAsync(budget.Token); }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            if (process.ExitCode != 0)
            {
                var diagnostic = (await stdout + "\n" + await stderr)
                    .Replace(app.Environment["RUTITAS_M08_JWT_A"]!, "[JWT oculto]", StringComparison.Ordinal)
                    .Replace(app.Environment["RUTITAS_M08_CERT"]!, "[certificado oculto]", StringComparison.Ordinal);
                Assert.Fail($"Gradle devolvió {process.ExitCode}.\n{diagnostic}");
            }

            foreach (var id in new[] { repeated, own })
            {
                var state = await ReadAsync(id);
                Assert.True(state["Binding"].IsBsonNull);
                Assert.Equal(2L, state["Revision"].ToInt64());
            }
            Assert.Equal(staleOriginal, await ReadAsync(stale));
            Assert.Equal(otherOriginal, await ReadAsync(other));
            Assert.Equal(bOriginal, await ReadAsync(shared));

            Task<BsonDocument> ReadAsync(string id) =>
                rows.Find(new BsonDocument("_id", id)).SingleAsync();
        }
        finally { await mongo.DropDatabaseAsync(databaseName); }

        HttpClient CreateClient() => new(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, presented, _, errors) =>
                presented is not null && presented.RawData.AsSpan().SequenceEqual(certificate.RawData) &&
                (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None
        }) { BaseAddress = url };
    }

    private static string NewId() => Guid.NewGuid().ToString("D");

    private sealed class AndroidRevocationLabFactAttribute : FactAttribute
    {
        public AndroidRevocationLabFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("RUTITAS_PUSH_P1_TEST_MONGO") != "1" ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RUTITAS_M08_ANDROID_DIR")))
                Skip = "Requires isolated MongoDB and the ANDROID-081 Gradle checkout.";
        }
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        if (!OperatingSystem.IsWindows())
            return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null,
                X509KeyStorageFlags.EphemeralKeySet);

        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var pfx = generated.Export(X509ContentType.Pkcs12, password);
        try
        {
            return X509CertificateLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.UserKeySet);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }
}
