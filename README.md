# Release Manager

Release Manager is a Windows desktop tool that helps package and publish .NET / MSIX applications to GitHub Releases from one focused interface.

It is built for teams that want to:

- restore dependencies for a target project
- build an MSIX package
- generate an `.appinstaller` file
- create and push a Git tag
- create a GitHub Release
- upload release assets such as `.msixbundle` and `.appinstaller`

## Tech Stack

- .NET 9 (`net9.0-windows`)
- WPF
- Windows Forms integration for folder selection
- [AdonisUI](https://github.com/benruehl/adonis-ui) for the desktop UI
- [Octokit](https://github.com/octokit/octokit.net) for GitHub API integration
- `System.Drawing.Common`

Project dependencies are declared in `ReleaseManager.csproj`.

## What This App Does

Release Manager does not deploy itself. Instead, it points to another Windows application project and runs that project's release flow.

The app can:

1. Read project metadata from files such as `Directory.Build.props`, `Package.appxmanifest`, and `msix.settings.json`
2. Detect the release version
3. Run `dotnet restore`
4. Build a packaging project (`*.wapproj`) through MSBuild
5. Generate an `.appinstaller` file for distribution
6. Create the `vX.Y.Z` Git tag
7. Publish a GitHub Release and upload build artifacts

## Required Target Project Files

The target application you want to publish should provide most or all of these files:

- `Directory.Build.props`
- `*.wapproj`
- `Package.appxmanifest`
- `msix.settings.json`
- `scripts/New-AppInstaller.ps1`

The packaging output is expected under an `AppPackages` folder so Release Manager can find the generated `.msixbundle`.

## How To Use

1. Open Release Manager.
2. Select the root folder of the application you want to publish.
3. Fill in or autofill:
   - GitHub owner
   - GitHub repository
   - package name
   - publisher
   - main executable
   - architecture
4. Optionally add a GitHub personal access token if the repository or release operation requires authentication.
5. Enter release notes.
6. Choose which steps to run:
   - Restore Dependencies
   - Build MSIX Package
   - Generate App Installer
   - Create Git Tag
   - Push Tag to GitHub
   - Create GitHub Release
7. Click `Create Release`.
8. Review progress in the `Build Output` tab.

## Screenshots

You can add screenshots here before publishing the repository. Good candidates are:

- the Settings tab with sample non-sensitive values
- the Create Release tab showing the available steps
- the Build Output tab showing a successful run with secrets redacted

Example markdown:

```md
![Settings screen](docs/images/settings.png)
![Release flow](docs/images/create-release.png)
![Build output](docs/images/build-output.png)
```

## Security Notes

- Sensitive settings are stored in the current Windows user's `%AppData%\\ReleaseManager\\settings.json`, not in the repository.
- This repository ignores local build output and machine-specific folders through `.gitignore`.
- Certificate files such as `*.pfx` are ignored and should not be committed.
- GitHub tokens and certificate passwords should be treated as secrets and rotated if they were ever exposed elsewhere.
- Review staged files before every push, especially before making the repository public.

## Public Repository Checklist

Before publishing this repository to GitHub:

1. Make sure `bin/`, `obj/`, `.vs/`, `artifacts/`, `.appdata/`, `.dotnet/`, and `.nuget/` are not committed.
2. Do not commit `*.pfx`, tokens, passwords, or local settings files.
3. Verify that screenshots, logs, and copied terminal output do not contain sensitive values.
4. If any secret was committed previously, remove it from git history and rotate it before making the repository public.

## Build This App

To build Release Manager itself:

```powershell
dotnet restore
dotnet build ReleaseManager.csproj
```

## Repository Structure

- `MainWindow.xaml` and `MainWindow.xaml.cs`: main UI and release workflow
- `Services/BuildService.cs`: restore, package build, app installer generation, git tag flow
- `Services/GitHubService.cs`: GitHub release creation and asset upload
- `Services/ConfigAutofillService.cs`: project metadata discovery
- `Services/SettingsService.cs`: local settings persistence
- `Models/AppSettings.cs`: operator settings model

## Future Improvements

- step-by-step execution mode with pause and confirmation between stages
- stronger secret handling so tokens and passwords are never persisted locally
- richer validation for target project requirements before release starts
- packaging templates and sample scripts for easier first-time setup
- better release summaries and exportable logs
