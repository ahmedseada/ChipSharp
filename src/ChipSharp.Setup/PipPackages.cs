using System.Diagnostics;
using ChipSharp.Abstractions;

namespace ChipSharp.Setup;

/// <summary>Installs the packages of a Python tool (<see cref="ToolEntry.Packages"/>) into it.</summary>
public interface IPackageInstaller
{
    /// <summary>Installs the packages <paramref name="list"/> pins into the Python <paramref name="python"/>.</summary>
    /// <exception cref="ChipSharpException">One cannot be installed.</exception>
    Task InstallAsync(string python, string list, CancellationToken cancellationToken);
}

/// <summary>
/// pip, the Python's own: <c>python -I -m pip install --require-hashes --no-deps --only-binary=:all: -r &lt;list&gt;</c>.
/// Every package is pinned to a version and the SHA-256 of its wheel (setup/esp-idf-python.txt), so pip installs those
/// wheels and nothing else: <c>--require-hashes</c> refuses a line without a hash and a download whose hash differs,
/// <c>--no-deps</c> takes no package the list does not name, <c>--only-binary=:all:</c> builds nothing from source. The
/// Python runs isolated (<c>-I</c>: no PYTHONPATH, no user site-packages) and pip without its configuration files
/// (PIP_CONFIG_FILE is the null device) and without questions. The packages go into the Python's own folder; nothing else
/// changes (no PATH, no registry).
/// </summary>
public sealed class PipPackages : IPackageInstaller
{
    /// <summary>pip's arguments after the Python's, for <paramref name="list"/>.</summary>
    public static IReadOnlyList<string> Arguments(string list) =>
    [
        "-I", "-m", "pip", "install", "--require-hashes", "--no-deps", "--only-binary=:all:", "--disable-pip-version-check",
        "--no-warn-script-location", "--no-input", "-r", list,
    ];

    public async Task InstallAsync(string python, string list, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(python);
        ArgumentException.ThrowIfNullOrWhiteSpace(list);
        if (!File.Exists(list))
        {
            throw new ChipSharpException($"The list of the Python packages to install, '{list}', is not there (it ships beside setup/tools.json).");
        }

        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(list))!,
        };
        foreach (var argument in Arguments(list))
        {
            start.ArgumentList.Add(argument);
        }

        // pip's own settings for this run only: no configuration file, no questions
        start.Environment["PIP_CONFIG_FILE"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        start.Environment["PIP_NO_INPUT"] = "1";
        (int ExitCode, string Output) result;
        try
        {
            using var process = Process.Start(start) ?? throw new ChipSharpException($"pip did not start ({python}).");
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ctrl+C: pip has no console of its own to see it (CreateNoWindow), and the Python it runs from is deleted
                // next, which Windows refuses while it runs
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            result = (process.ExitCode, await output.ConfigureAwait(false) + await errors.ConfigureAwait(false));
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ChipSharpException($"pip could not be started with '{python}': {e.Message}", e);
        }

        if (result.ExitCode != 0)
        {
            throw new ChipSharpException($"pip could not install the packages of '{Path.GetFileName(list)}' into '{python}' (exit code " +
                $"{result.ExitCode}): {string.Join("\n  ", result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(15))}");
        }
    }
}
