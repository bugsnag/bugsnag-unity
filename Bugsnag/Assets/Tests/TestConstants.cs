namespace BugsnagUnityTests
{
    // Shared placeholder values for unit tests. These are not real credentials.
    internal static class TestConstants
    {
        // Deliberately not shaped like a real 32 character hex API key, so secret scanners don't flag it.
        // Must not start with "00000", which selects the secondary endpoints.
        public const string ApiKey = "test-key";
    }
}
