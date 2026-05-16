using Octokit;
using System.Windows.Media;
using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;

namespace ReleaseManager.Services
{
    public class GitHubService
    {
        public async Task CreateGitHubRelease(
            string owner,
            string repo,
            string? token,
            string version,
            string releaseNotes,
            string projectRootPath,
            Action<string, Brush?> logCallback)
        {
            try
            {
                var client = string.IsNullOrEmpty(token)
                    ? new GitHubClient(new ProductHeaderValue("ReleaseManager"))
                    : new GitHubClient(new ProductHeaderValue("ReleaseManager"))
                    {
                        Credentials = new Credentials(token)
                    };

                logCallback("Authenticating with GitHub...", null);

                var releaseInput = new NewRelease($"v{version}")
                {
                    Body = string.IsNullOrEmpty(releaseNotes)
                        ? $"Release v{version}"
                        : releaseNotes,
                    Draft = false,
                    Prerelease = false
                };

                logCallback($"Creating release v{version}...", null);
                var release = await client.Repository.Release.Create(owner, repo, releaseInput);

                logCallback($"✓ Release created: {release.HtmlUrl}", Brushes.LimeGreen);

                // Try to upload assets
                await UploadReleaseAssets(client, owner, repo, version, release, projectRootPath, logCallback);
            }
            catch (ApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                logCallback($"⚠ GitHub release creation requires authentication or the repository doesn't exist", Brushes.Orange);
                logCallback($"You can manually upload assets to the GitHub release", Brushes.Orange);
                throw;
            }
            catch (Exception ex)
            {
                logCallback($"Error creating GitHub release: {ex.Message}", Brushes.Red);
                throw;
            }
        }

        private async Task UploadReleaseAssets(
            GitHubClient client,
            string owner,
            string repo,
            string version,
            Release release,
            string projectRootPath,
            Action<string, Brush?> logCallback)
        {
            try
            {
                logCallback("Searching for build artifacts...", null);

                var msixFiles = Directory.GetFiles(projectRootPath, "*.msixbundle", SearchOption.AllDirectories)
                    .Where(file =>
                        file.IndexOf("AppPackages", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        (Path.GetFileName(file).Contains(version, StringComparison.OrdinalIgnoreCase) ||
                         Path.GetDirectoryName(file)?.Contains(version, StringComparison.OrdinalIgnoreCase) == true))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .ToArray();

                if (msixFiles.Length == 0)
                {
                    logCallback($"Warning: No MSIX bundle found for version {version}", Brushes.Orange);
                }

                foreach (var msixFile in msixFiles)
                {
                    logCallback($"Uploading {Path.GetFileName(msixFile)}...", null);
                    var assetUpload = new ReleaseAssetUpload
                    {
                        FileName = Path.GetFileName(msixFile),
                        ContentType = "application/octet-stream",
                        RawData = File.OpenRead(msixFile)
                    };

                    await client.Repository.Release.UploadAsset(release, assetUpload);
                    logCallback($"✓ Uploaded {Path.GetFileName(msixFile)}", Brushes.LimeGreen);
                }

                // Find App Installer
                var appInstallerFile = Path.Combine(projectRootPath, "CodeSolution.appinstaller");
                if (File.Exists(appInstallerFile))
                {
                    logCallback("Uploading CodeSolution.appinstaller...", null);
                    var assetUpload = new ReleaseAssetUpload
                    {
                        FileName = "CodeSolution.appinstaller",
                        ContentType = "application/xml",
                        RawData = File.OpenRead(appInstallerFile)
                    };

                    await client.Repository.Release.UploadAsset(release, assetUpload);
                    logCallback("✓ Uploaded CodeSolution.appinstaller", Brushes.LimeGreen);
                }
                else
                {
                    logCallback("⚠ CodeSolution.appinstaller not found for upload", Brushes.Orange);
                }
            }
            catch (Exception ex)
            {
                logCallback($"Warning: Could not upload assets: {ex.Message}", Brushes.Orange);
                logCallback("You may need to upload them manually to GitHub Releases", Brushes.Orange);
            }
        }
    }
}
