using System.Runtime.CompilerServices;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

public static class VerifyConfig
{
    [ModuleInitializer]
    public static void Initialize()
    {
        // Snapshots live next to the tests, one folder per project, and are committed as *.verified.json.
        Verifier.UseProjectRelativeDirectory("Snapshots");
        VerifierSettings.DisableRequireUniquePrefix();
    }
}
