using FreeW.App.Avalonia.Platform;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsInstalledOfficeFontTests
{
    [Fact]
    public void Existing_Aptos_is_preserved_without_discovering_or_registering_other_fonts()
    {
        var services = new FakeServices { Available = true };

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeFalse();

        services.Events.Should().Equal("available");
    }

    [Fact]
    public void Missing_Office_apps_leave_the_normal_font_fallback_unchanged()
    {
        var services = new FakeServices();

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeFalse();

        services.Searches.Should().Equal(MacOsInstalledOfficeFonts.BundleIdentifiers);
        services.Reads.Should().BeEmpty();
        services.Registrations.Should().BeEmpty();
    }

    [Fact]
    public void First_complete_verified_app_supplies_all_four_faces_before_font_caches_start()
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        services.AddBundle(1, "excel.app");

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeTrue();

        services.Searches.Should().Equal(MacOsInstalledOfficeFonts.BundleIdentifiers[0]);
        services.Reads.Should().HaveCount(4);
        services.Registrations.Should().Equal(services.Reads);
        services.Rollbacks.Should().BeEmpty();
        services.Events.IndexOf("register:" + services.Registrations[0]).Should()
            .BeGreaterThan(services.Events.IndexOf("read:" + services.Reads[^1]));
    }

    [Fact]
    public void A_discovered_app_with_the_wrong_bundle_identity_is_not_a_font_source()
    {
        var services = new FakeServices();
        services.AddBundle(0, "wrong.app", actualIdentifier: "other.application");
        services.AddBundle(1, "excel.app");

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeTrue();

        services.Reads.Should().OnlyContain(path => path.StartsWith("excel.app", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("family")]
    [InlineData("postscript")]
    [InlineData("traits")]
    [InlineData("missing")]
    public void Incomplete_or_malformed_families_are_rejected_before_any_registration(string defect)
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        services.AddBundle(1, "excel.app");
        var path = FakeServices.FacePath("word.app", "Aptos-Italic.ttf");
        services.Fonts[path] = defect switch
        {
            "family" => new("Other Family", "Aptos-Italic", 1),
            "postscript" => new("Aptos", "Aptos-SemiBoldItalic", 1),
            "traits" => new("Aptos", "Aptos-Italic", 0),
            _ => null,
        };

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeTrue();

        services.Registrations.Should().HaveCount(4).And
            .OnlyContain(value => value.StartsWith("excel.app", StringComparison.Ordinal));
        services.Rollbacks.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inaccessible_candidate_is_skipped_without_changing_its_files(bool unauthorized)
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        services.AddBundle(3, "onenote.app");
        services.ReadFailure = path => path.StartsWith("word.app", StringComparison.Ordinal)
            ? unauthorized ? new UnauthorizedAccessException() : new IOException()
            : null;

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeTrue();

        services.Registrations.Should().HaveCount(4).And
            .OnlyContain(value => value.StartsWith("onenote.app", StringComparison.Ordinal));
    }

    [Fact]
    public void Partial_registration_rolls_back_only_owned_successes_and_never_mixes_app_versions()
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        services.AddBundle(1, "excel.app");
        services.FailRegistrationAt = 2;

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeFalse();

        services.Registrations.Should().HaveCount(3);
        services.Rollbacks.Should().Equal(services.Registrations.Take(2).Reverse());
        services.Searches.Should().Equal(MacOsInstalledOfficeFonts.BundleIdentifiers[0]);
    }

    [Fact]
    public void Expected_registration_access_failure_also_rolls_back_owned_fonts()
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        services.RegistrationFailure = new IOException();
        services.FailRegistrationAt = 1;

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeFalse();

        services.Rollbacks.Should().Equal(services.Registrations[0]);
    }

    [Fact]
    public void Rollback_access_failure_does_not_skip_remaining_owned_cleanup()
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        services.FailRegistrationAt = 2;
        services.RollbackFailure = new UnauthorizedAccessException();

        MacOsInstalledOfficeFonts.TryLoad(services).Should().BeFalse();

        services.Rollbacks.Should().Equal(services.Registrations.Take(2).Reverse());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fatal_runtime_errors_are_not_treated_as_missing_optional_fonts(bool badImage)
    {
        var services = new FakeServices();
        services.AddBundle(0, "word.app");
        var failure = badImage ? (Exception)new BadImageFormatException() : new OutOfMemoryException();
        services.ReadFailure = _ => failure;

        var act = () => MacOsInstalledOfficeFonts.TryLoad(services);

        act.Should().Throw<Exception>().Which.Should().BeSameAs(failure);
        services.Registrations.Should().BeEmpty();
    }

    private sealed class FakeServices : IInstalledOfficeFontServices
    {
        private readonly Dictionary<string, string> _applications = [];
        private readonly Dictionary<string, string> _identifiers = [];
        internal Dictionary<string, InstalledOfficeFontDescriptor?> Fonts { get; } = [];
        internal List<string> Events { get; } = [];
        internal List<string> Searches { get; } = [];
        internal List<string> Reads { get; } = [];
        internal List<string> Registrations { get; } = [];
        internal List<string> Rollbacks { get; } = [];
        internal bool Available { get; init; }
        internal int FailRegistrationAt { get; set; } = -1;
        internal Exception? RegistrationFailure { get; set; }
        internal Exception? RollbackFailure { get; set; }
        internal Func<string, Exception?>? ReadFailure { get; set; }

        internal static string FacePath(string app, string file) =>
            Path.Combine(app, "Contents", "Resources", "DFonts", file);

        internal void AddBundle(int index, string app, string? actualIdentifier = null)
        {
            var identifier = MacOsInstalledOfficeFonts.BundleIdentifiers[index];
            _applications[identifier] = app;
            _identifiers[app] = actualIdentifier ?? identifier;
            Fonts[FacePath(app, "Aptos.ttf")] = new("Aptos", "Aptos", 0);
            Fonts[FacePath(app, "Aptos-Bold.ttf")] = new("Aptos", "Aptos-Bold", 2);
            Fonts[FacePath(app, "Aptos-Italic.ttf")] = new("Aptos", "Aptos-Italic", 1);
            Fonts[FacePath(app, "Aptos-Bold-Italic.ttf")] = new("Aptos", "Aptos-BoldItalic", 3);
        }

        public bool IsAptosAvailable() { Events.Add("available"); return Available; }
        public string? FindApplication(string identifier)
        {
            Events.Add("find:" + identifier);
            Searches.Add(identifier);
            return _applications.GetValueOrDefault(identifier);
        }
        public string? GetBundleIdentifier(string app) => _identifiers.GetValueOrDefault(app);
        public InstalledOfficeFontDescriptor? ReadFont(string path)
        {
            Events.Add("read:" + path);
            Reads.Add(path);
            if (ReadFailure?.Invoke(path) is { } error) throw error;
            return Fonts.GetValueOrDefault(path);
        }
        public bool RegisterForProcess(string path)
        {
            Events.Add("register:" + path);
            var index = Registrations.Count;
            Registrations.Add(path);
            if (index != FailRegistrationAt) return true;
            if (RegistrationFailure is not null) throw RegistrationFailure;
            return false;
        }
        public void UnregisterForProcess(string path)
        {
            Rollbacks.Add(path);
            if (RollbackFailure is not null) throw RollbackFailure;
        }
    }
}
