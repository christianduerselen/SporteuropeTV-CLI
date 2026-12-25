using System.Text.Json.Nodes;
using SporteuropeTV.Cli;
using SporteuropeTV.Cli.Api;

namespace Setv.Tests;

public sealed class SporteuropeClientTests : IDisposable
{
    private static readonly Credentials Valid = new(FakeSporteurope.Email, FakeSporteurope.Password);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "setv-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeSporteurope _api = new();

    private string SessionFile => Path.Combine(_directory, "session.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private sealed class Fixed(Credentials? credentials) : ICredentialProvider
    {
        public Credentials? Resolve() => credentials;
    }

    private SporteuropeClient Client(Credentials? credentials = null, Settings? settings = null) =>
        new(settings ?? new Settings(), new SessionStore(SessionFile), new Fixed(credentials), _api);

    [Fact]
    public async Task Session_is_kept_between_runs()
    {
        using (var first = Client())
            await first.SignInAsync(Valid);

        using var second = Client();
        var user = await second.UserAsync();

        Assert.Equal("Test Creator", user.Str("name"));
        Assert.Equal(1, _api.SignInAttempts);
        Assert.DoesNotContain("session-1", File.ReadAllText(SessionFile)); // not stored in the clear
        Assert.StartsWith("setv/", _api.LastUserAgent);
    }

    [Fact]
    public async Task Without_session_the_client_signs_in_by_itself()
    {
        using var client = Client(Valid);

        var user = await client.UserAsync();

        Assert.Equal("Test Creator", user.Str("name"));
        Assert.Equal(1, _api.SignInAttempts);
    }

    [Fact]
    public async Task Expired_session_is_renewed_once_and_the_call_repeated()
    {
        using (var first = Client())
            await first.SignInAsync(Valid);
        _api.ValidSession = null; // the platform forgot the session
        _api.Devices.Clear();

        using var client = Client(Valid);
        var user = await client.UserAsync();

        Assert.Equal("Test Creator", user.Str("name"));
        Assert.Equal(2, _api.SignInAttempts);
    }

    [Fact]
    public async Task Expired_session_without_sign_in_data_is_reported()
    {
        using (var first = Client())
            await first.SignInAsync(Valid);
        _api.ValidSession = null;

        using var client = Client();
        var error = await Assert.ThrowsAsync<SetvException>(() => client.UserAsync());

        Assert.Equal(ExitCodes.NotSignedIn, error.ExitCode);
        Assert.Equal(1, _api.SignInAttempts);
    }

    [Fact]
    public async Task Without_session_and_sign_in_data_nothing_is_sent()
    {
        using var client = Client();

        var error = await Assert.ThrowsAsync<SetvException>(() => client.UserAsync());

        Assert.Equal(ExitCodes.NotSignedIn, error.ExitCode);
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task Wrong_password_is_reported_once_without_repeating_it()
    {
        using var client = Client(new Credentials(FakeSporteurope.Email, "wrong-secret"));

        var error = await Assert.ThrowsAsync<SetvException>(() => client.UserAsync());

        Assert.Equal(ExitCodes.NotSignedIn, error.ExitCode);
        Assert.Contains("auth.invalid_credentials", error.Message);
        Assert.DoesNotContain("wrong-secret", error.Message);
        Assert.Equal(1, _api.SignInAttempts); // no second try: repeated failures can lock an account
        Assert.False(File.Exists(SessionFile));
    }

    [Fact]
    public async Task At_the_device_limit_sign_in_stops_and_names_the_devices()
    {
        _api.Devices.Add(new("phone", "Safari (Mobile)", 1_000));
        _api.Devices.Add(new("laptop", "Chrome", 2_000));
        using var client = Client();

        var error = await Assert.ThrowsAsync<SetvException>(() => client.SignInAsync(Valid));

        Assert.Equal(ExitCodes.DeviceLimit, error.ExitCode);
        Assert.Contains("Safari (Mobile)", error.Message);
        Assert.Contains("Chrome", error.Message);
        Assert.Equal(["phone", "laptop"], _api.Devices.Select(d => d.Id));
    }

    [Fact]
    public async Task On_request_the_least_recently_used_device_makes_room()
    {
        _api.Devices.Add(new("laptop", "Chrome", 2_000));
        _api.Devices.Add(new("phone", "Safari (Mobile)", 1_000));
        using var client = Client(settings: new Settings { OnDeviceLimit = Settings.ReplaceOldestOnDeviceLimit });

        await client.SignInAsync(Valid);

        Assert.Equal(["laptop", "session-2"], _api.Devices.Select(d => d.Id));
        Assert.True(client.HasSession);
    }

    [Fact]
    public async Task A_sign_out_link_that_leaves_the_api_is_not_followed()
    {
        _api.DeviceLimit = 1;
        _api.Devices.Add(new("phone", "Safari (Mobile)", 1_000, DeleteUrl: "https://elsewhere.example/api/signed/devices/sig/phone"));
        using var client = Client();

        var error = await Assert.ThrowsAsync<SetvException>(() => client.SignInAsync(Valid, DeviceLimitPolicy.ReplaceOldest));

        Assert.Equal(ExitCodes.DeviceLimit, error.ExitCode);
        Assert.DoesNotContain(_api.Calls, c => c.Contains("elsewhere.example"));
    }

    [Fact]
    public async Task Writing_sends_the_csrf_token_of_the_session()
    {
        using var client = Client(Valid);

        var created = await client.CallAsync("POST", "frontend/personal/assets", new JsonObject { ["status"] = "DRAFT" });

        Assert.Equal("new-1", created.At("data").Str("id"));
        Assert.Equal("tok==", _api.LastXsrfHeader); // URL-decoded cookie value
        Assert.Equal("application/json", _api.LastWriteContentType);
    }

    [Fact]
    public async Task A_call_without_an_answer_body_such_as_delete_succeeds()
    {
        using var client = Client(Valid);

        var answer = await client.CallAsync("DELETE", "frontend/personal/assets/post-1");

        Assert.Null(answer);
        Assert.Equal("tok==", _api.LastXsrfHeader);
        Assert.Contains("DELETE /api/frontend/personal/assets/post-1", _api.Calls);
    }

    [Fact]
    public async Task Signing_out_ends_the_session_on_the_platform_and_locally()
    {
        using (var client = Client())
        {
            await client.SignInAsync(Valid);
            await client.SignOutAsync();
        }

        Assert.Null(_api.ValidSession);
        Assert.Empty(_api.Devices);
        Assert.False(File.Exists(SessionFile));
        using var later = Client();
        Assert.False(later.HasSession);
    }

    [Fact]
    public void Unreadable_session_file_means_signed_out_not_a_crash()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SessionFile, "not a session");

        using var client = Client();

        Assert.False(client.HasSession);
    }
}

public class CredentialTests
{
    [Fact]
    public void Helper_may_print_just_the_password()
    {
        Assert.Equal((null, "s3cret pass"), CredentialProvider.ParseHelperOutput("s3cret pass\r\n"));
        Assert.Equal((null, "first"), CredentialProvider.ParseHelperOutput("first\nsecond\n"));
    }

    [Fact]
    public void Helper_may_print_a_password_manager_item()
    {
        var bitwardenItem = """{"object":"item","name":"sporteurope.tv","login":{"username":"creator@example.org","password":"s3cret"}}""";
        Assert.Equal(("creator@example.org", "s3cret"), CredentialProvider.ParseHelperOutput(bitwardenItem));
        Assert.Equal(("a@b.c", "p"), CredentialProvider.ParseHelperOutput("""{"email":"a@b.c","password":"p"}"""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("""{"login":{"username":"a@b.c"}}""")]
    public void Helper_without_password_is_an_error(string output) =>
        Assert.Throws<SetvException>(() => CredentialProvider.ParseHelperOutput(output));

    [Fact]
    public void Given_values_are_used_and_the_password_stays_out_of_text()
    {
        var credentials = new CredentialProvider(new Settings(), "a@b.c", "s3cret").Resolve();

        Assert.Equal(new Credentials("a@b.c", "s3cret"), credentials);
        Assert.DoesNotContain("s3cret", credentials!.ToString());
    }
}
