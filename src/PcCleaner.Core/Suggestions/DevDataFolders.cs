using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>
/// Data of developer tools that no installed-program list mentions: command-line tools, package managers and SDKs.
/// "Not installed" or "not used for long" proves nothing about them, so their folders are never suggested as leftovers or
/// stale files. The known caches are still offered by <see cref="CacheDetector"/>, which knows what can be downloaded again.
/// </summary>
internal static class DevDataFolders
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        // JavaScript
        "npm", "npm-cache", "pnpm", "pnpm-cache", "pnpm-state", "pnpm-store", "Yarn", "node-gyp", "nvm", "fnm", "fnm_multishells",
        "Volta", "corepack", "deno", "bun", "electron", "electron-builder", "ms-playwright", "ms-playwright-go", "Cypress", "puppeteer",
        "typescript", "turborepo",
        // Python
        "pip", "pipx", "pypa", "pypoetry", "virtualenv", "uv", "conda", "jupyter", "ipython", "matplotlib", "huggingface",
        // .NET, JVM, C / C++
        "NuGet", "vcpkg", "conan", "ccache", "sccache", "Gradle", "Maven", "Kotlin", "Coursier",
        // Go, Rust, PHP, Dart, Android
        "go-build", "gopls", "golangci-lint", "cargo", "rustup", "Composer", "Pub", "flutter", "Android",
        // Infrastructure and other command-line tools
        "helm", "kubectl", "terraform", "terraform.d", "pulumi", "gcloud", "gh", "GitHub CLI", "Ollama", "nvim", "nvim-data",
    };

    /// <summary>Variables that name a tool's home or cache folder; some hold a list separated by semicolons.</summary>
    private static readonly string[] Variables =
    [
        "GRADLE_USER_HOME", "MAVEN_USER_HOME", "CARGO_HOME", "RUSTUP_HOME", "GOPATH", "GOMODCACHE", "GOCACHE", "GOROOT", "NUGET_PACKAGES",
        "DOTNET_ROOT", "DOTNET_CLI_HOME", "NPM_CONFIG_CACHE", "NPM_CONFIG_PREFIX", "PNPM_HOME", "YARN_CACHE_FOLDER", "NVM_HOME", "FNM_DIR",
        "VOLTA_HOME", "BUN_INSTALL", "DENO_DIR", "PLAYWRIGHT_BROWSERS_PATH", "CYPRESS_CACHE_FOLDER", "PUPPETEER_CACHE_DIR",
        "PIP_CACHE_DIR", "PIPX_HOME", "UV_CACHE_DIR", "UV_PYTHON_INSTALL_DIR", "POETRY_HOME", "POETRY_CACHE_DIR", "PYENV_ROOT",
        "CONDA_PREFIX", "CONDA_PKGS_DIRS", "CONDA_ENVS_PATH", "HF_HOME", "TORCH_HOME", "OLLAMA_MODELS", "FLUTTER_ROOT", "FLUTTER_HOME",
        "PUB_CACHE", "COMPOSER_HOME", "COMPOSER_CACHE_DIR", "VCPKG_ROOT", "ANDROID_USER_HOME", "ANDROID_AVD_HOME", "ANDROID_NDK_HOME",
    ];

    /// <summary>True for a top-level AppData / ProgramData folder that belongs to a developer tool.</summary>
    public static bool IsDevDataName(string name) => Names.Contains(name);

    /// <summary>
    /// The folders the user's environment points tools at (also outside the profile, e.g. <c>D:\gradle</c>). A drive root,
    /// the profile and the folders above it are ignored: such a value would silence every suggestion.
    /// </summary>
    public static IReadOnlyList<string> FromEnvironment(IEnvironmentInfo env)
    {
        var vars = new Dictionary<string, string>(env.EnvironmentVariables, StringComparer.OrdinalIgnoreCase);
        var profile = Absolute(env.UserProfile);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in Variables)
        {
            if (!vars.TryGetValue(name, out var value)) continue;
            foreach (var entry in value.Split(';'))
            {
                if (Absolute(entry.Trim().Trim('"')) is not { } path || PathUtil.IsDriveRoot(path)) continue;
                if (profile is not null && PathUtil.IsSameOrUnder(profile, path)) continue;
                result.Add(path);
            }
        }
        return [.. result];
    }

    private static string? Absolute(string? p)
    {
        if (string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p)) return null;
        try { return PathUtil.Normalize(p); }
        catch (ArgumentException) { return null; }
    }
}
