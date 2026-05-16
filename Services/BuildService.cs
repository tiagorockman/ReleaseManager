using System.Diagnostics;
using System.Windows.Media;
using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace ReleaseManager.Services
{
    public class BuildService
    {
        public string DetectVersionFromDirectoryBuildProps(string projectRootPath)
        {
            var buildPropsPath = Path.Combine(projectRootPath, "Directory.Build.props");
            if (!File.Exists(buildPropsPath))
                return string.Empty;

            var content = File.ReadAllText(buildPropsPath);
            var match = System.Text.RegularExpressions.Regex.Match(content, @"<VersionPrefix>([\d.]+)</VersionPrefix>");
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        public async Task RestoreDependencies(string projectRootPath, Action<string, Brush?> logCallback)
        {
            await RunCommand("dotnet", "restore", projectRootPath, logCallback);
        }

        public async Task BuildMsixPackage(
            string projectRootPath,
            string architecture,
            string packageCertificatePassword,
            Action<string, Brush?> logCallback)
        {
            var waprojFiles = Directory.GetFiles(projectRootPath, "*.wapproj", SearchOption.AllDirectories);

            if (!waprojFiles.Any())
                throw new FileNotFoundException("Could not find .wapproj file in project");

            var msBuildPath = FindMsBuildPath();
            if (string.IsNullOrWhiteSpace(msBuildPath))
            {
                throw new FileNotFoundException(
                    "Could not find Visual Studio MSBuild. Install the MSIX/Desktop Bridge build tools in Visual Studio, or ensure MSBuild.exe is available.");
            }

            var args = $"\"{waprojFiles.First()}\" /restore /t:Build /p:Configuration=Release /p:Platform={architecture}";
            if (!string.IsNullOrWhiteSpace(packageCertificatePassword))
            {
                logCallback("Using configured package signing certificate password for MSIX signing...", null);
                args += $" /p:PackageCertificatePassword=\"{packageCertificatePassword.Replace("\"", "\\\"")}\"";
            }

            await RunCommand(msBuildPath, args, projectRootPath, logCallback);
        }

        public async Task GenerateAppInstaller(
            string projectRootPath,
            string version,
            string packageName,
            string publisher,
            string mainPackageUri,
            string mainExecutable,
            Action<string, Brush?> logCallback)
        {
            var scriptPath = Path.Combine(projectRootPath, "scripts", "New-AppInstaller.ps1");
            if (!File.Exists(scriptPath))
            {
                logCallback($"Warning: App Installer script not found at {scriptPath}", Brushes.Orange);
                return;
            }

            var outputPath = Path.Combine(projectRootPath, "CodeSolution.appinstaller");
            var psCommand = $@"
& '{scriptPath}' `
  -Version '{version}.0' `
  -PackageName '{packageName}' `
  -Publisher '{publisher}' `
  -MainPackageUri '{mainPackageUri}' `
  -MainExecutable '{mainExecutable}' `
  -OutputPath '{outputPath}'
";

            await RunPowerShellCommand(psCommand, projectRootPath, logCallback);
        }

        public string FindLatestMsixBundle(string projectRootPath, string version)
        {
            var candidatePatterns = new List<string>
            {
                $"*{version}*.msixbundle",
                $"*.{version}.0*.msixbundle",
                "*.msixbundle"
            };

            foreach (var pattern in candidatePatterns)
            {
                var match = Directory.GetFiles(projectRootPath, pattern, SearchOption.AllDirectories)
                    .Where(file => file.IndexOf("AppPackages", StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(match))
                {
                    return match;
                }
            }

            return string.Empty;
        }

        public async Task CreateAndPushGitTag(
            string projectRootPath,
            string version,
            bool pushToGitHub,
            Action<string, Brush?> logCallback)
        {
            var tag = $"v{version}";

            try
            {
                logCallback($"Creating git tag: {tag}", null);
                await RunCommand("git", $"tag {tag}", projectRootPath, logCallback);
            }
            catch (Exception ex) when (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                logCallback($"Warning: git tag {tag} already exists. Starting recovery...", Brushes.Orange);
                logCallback($"Deleting local git tag: {tag}", null);
                await RunCommand("git", $"tag -d {tag}", projectRootPath, logCallback);

                if (pushToGitHub)
                {
                    logCallback($"Deleting remote git tag: {tag}", null);
                    await RunCommand("git", $"push origin :refs/tags/{tag}", projectRootPath, logCallback);
                }

                logCallback($"Creating git tag: {tag}", null);
                await RunCommand("git", $"tag {tag}", projectRootPath, logCallback);

                logCallback($"[OK] Git tag {tag} recreated after conflict", Brushes.LimeGreen);
            }

            if (pushToGitHub)
            {
                try
                {
                    logCallback($"Pushing tag to GitHub...", null);
                    await RunCommand("git", $"push origin {tag}", projectRootPath, logCallback);
                }
                catch (Exception ex) when (
                    ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("failed to push some refs", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("Updates were rejected", StringComparison.OrdinalIgnoreCase))
                {
                    logCallback($"Warning: git tag {tag} already exists on origin. Replacing it...", Brushes.Orange);
                    logCallback($"Deleting remote git tag: {tag}", null);
                    await RunCommand("git", $"push origin :refs/tags/{tag}", projectRootPath, logCallback);

                    logCallback($"Pushing tag to GitHub...", null);
                    await RunCommand("git", $"push origin {tag}", projectRootPath, logCallback);
                    logCallback($"[OK] Git tag {tag} pushed after remote replacement", Brushes.LimeGreen);
                }
            }
        }

        public async Task RemoveGitTag(
            string projectRootPath,
            string version,
            bool pushedToGitHub,
            Action<string, Brush?> logCallback)
        {
            var tag = $"v{version}";

            if (pushedToGitHub)
            {
                logCallback($"Removing remote git tag: {tag}", null);
                await RunCommand("git", $"push origin :refs/tags/{tag}", projectRootPath, logCallback);
            }

            logCallback($"Removing local git tag: {tag}", null);
            await RunCommand("git", $"tag -d {tag}", projectRootPath, logCallback);
        }

        private async Task RunCommand(string command, string args, string workingDirectory, Action<string, Brush?> logCallback)
        {
            await Task.Run(() =>
            {
                logCallback($"COMMAND:\n{command} {SanitizeCommandArguments(args)}\n", Brushes.DeepSkyBlue);

                var processInfo = new ProcessStartInfo
                {
                    FileName = command,
                    Arguments = args,
                    WorkingDirectory = workingDirectory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(processInfo))
                {
                    if (process == null)
                        throw new Exception($"Failed to start process: {command}");

                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();

                    Task.WaitAll(output, error);

                    if (!string.IsNullOrEmpty(output.Result))
                        logCallback(output.Result, Brushes.LimeGreen);

                    if (!string.IsNullOrEmpty(error.Result))
                        logCallback(error.Result, Brushes.Red);

                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        var details = !string.IsNullOrWhiteSpace(error.Result)
                            ? error.Result.Trim()
                            : output.Result.Trim();
                        throw new Exception(string.IsNullOrWhiteSpace(details)
                            ? $"{command} exited with code {process.ExitCode}"
                            : $"{command} exited with code {process.ExitCode}: {details}");
                    }
                }
            });
        }

        private async Task RunPowerShellCommand(string command, string workingDirectory, Action<string, Brush?> logCallback)
        {
            await Task.Run(() =>
            {
                logCallback($"COMMAND:\npowershell -NoProfile -Command {SanitizeCommandArguments(command)}\n", Brushes.DeepSkyBlue);

                var processInfo = new ProcessStartInfo
                {
                    FileName = "powershell",
                    Arguments = $"-NoProfile -Command \"{command.Replace("\"", "\\\"")}\"",
                    WorkingDirectory = workingDirectory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(processInfo))
                {
                    if (process == null)
                        throw new Exception("Failed to start PowerShell process");

                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();

                    Task.WaitAll(output, error);

                    if (!string.IsNullOrEmpty(output.Result))
                        logCallback(output.Result, Brushes.LimeGreen);

                    if (!string.IsNullOrEmpty(error.Result))
                        logCallback(error.Result, Brushes.Red);

                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        var details = !string.IsNullOrWhiteSpace(error.Result)
                            ? error.Result.Trim()
                            : output.Result.Trim();
                        throw new Exception(string.IsNullOrWhiteSpace(details)
                            ? $"PowerShell exited with code {process.ExitCode}"
                            : $"PowerShell exited with code {process.ExitCode}: {details}");
                    }
                }
            });
        }

        private string FindMsBuildPath()
        {
            var vsWherePath = @"C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe";
            if (File.Exists(vsWherePath))
            {
                var msBuildPath = RunProcessForSingleLine(
                    vsWherePath,
                    "-latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\\**\\Bin\\MSBuild.exe");

                if (!string.IsNullOrWhiteSpace(msBuildPath) && File.Exists(msBuildPath))
                {
                    return msBuildPath;
                }
            }

            var fallbackPaths = new[]
            {
                @"C:\Program Files (x86)\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
                @"C:\Program Files (x86)\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
                @"C:\Program Files (x86)\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
                @"C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
                @"C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
                @"C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
                @"D:\Program Files\Visual Studio\MSBuild\Current\Bin\MSBuild.exe"
            };

            return fallbackPaths.FirstOrDefault(File.Exists) ?? string.Empty;
        }

        private string SanitizeCommandArguments(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            return System.Text.RegularExpressions.Regex.Replace(
                value,
                @"(PackageCertificatePassword\s*=\s*[""']?)([^""'\s]+)([""']?)",
                "$1***REDACTED***$3",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        private string RunProcessForSingleLine(string fileName, string arguments)
        {
            var processInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(processInfo);
            if (process == null)
            {
                return string.Empty;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            return output
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?
                .Trim() ?? string.Empty;
        }
    }
}
