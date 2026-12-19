# 📺 TvFileExplorer — Android TV File Manager

[中文](readme.md)

A native **.NET for Android** file manager designed for Android TV / TV boxes, fully optimized for remote control D-pad focus navigation.

## ✨ Features

- 📁 **File Browsing & Management** — Browse internal storage and USB/SD drives; supports copy, move, delete, rename, create folder, multi-select batch actions, and search
- ⊞ **Grid & List Views** — Remembers view mode, sorting, and hidden-file preferences; list view displays file size, last modified time, and creation time
- 🌐 **Network Shares (SMB & FTP)** — Supports SMB1/2/3 and a zero-dependency native FTP client; LAN discovery, automatic credential persistence pinned to the main sidebar, remote browsing, download, upload, delete, and remote APK install; before overwriting an existing file on download, compares local/remote file size and date in a confirmation dialog
- 🖼️ **File Preview** — Built-in preview for images, audio, video, and text files, plus opening via system apps
- 📦 **APK Installer** — Inspect APK metadata and install local APK packages directly
- 🔄 **In-App Update Check** — Check the latest GitHub Release from both the main menu and Settings, view release notes, verify SHA-256 integrity, and download the APK directly to `Download` for installation; Settings displays the app version synced with the release tag
- 🎮 **TV Remote Optimized** — Custom D-pad boundary control and automatic focus on the first item when entering directories
- 🎨 **Theme Support** — Instant Light / Dark / Follow System theme switching
- 🌍 **Multi-Language Support** — Supports English and Simplified Chinese, follows system language by default, and saves manual language selection with instant hot reload

## 🏗️ Architecture

| Layer | Technology | Description |
|-------|------------|-------------|
| UI | Android XML Layouts + Activity + RecyclerView | Native TV focus management, landscape TV layout |
| MVVM | CommunityToolkit.Mvvm | Source generator, compatible with `TrimMode=full` |
| DI | Microsoft.Extensions.DependencyInjection | Built-in .NET DI container |
| SMB | SMBLibrary | Pure C# SMB1/SMB2/SMB3 client |
| FTP | Native TCP client (`AndroidFtpService`) | Zero third-party dependencies; supports UTF-8, EPSV/PASV, MLSD/LIST |

## 📦 Build Requirements

- .NET 10.0 SDK
- Android SDK (API 30+)
- Android workload: `dotnet workload install android`

## 🔧 Local Build

```bash
# Restore dependencies
dotnet restore

# Debug build
dotnet build -c Debug -f net10.0-android

# Release APK build
dotnet publish -c Release -f net10.0-android -p:AndroidPackageFormat=apk
```

## 🚀 Versioning & Automated Releases

Releases follow semantic versioning `vMAJOR.MINOR.PATCH` (e.g. `v0.2.0`, `v1.0.0`):

- **Major** (breaking changes, major architectural milestones) → `MAJOR + 1`
- **Minor** (new features, noticeable UI/UX enhancements) → `MINOR + 1`
- **Patch** (bug fixes, refactoring, docs, CI) → `PATCH + 1`

Before pushing to remote, run the release script (or invoke the `release-publish` skill):

```powershell
# Preview the next version and release report
./build/Publish-Release.ps1 -DryRun

# Sync csproj version, update CHANGELOG.md, create an annotated tag with release notes, and push to trigger CI
./build/Publish-Release.ps1
```

Pushing a `v*` tag triggers [.github/workflows/release-android.yml](.github/workflows/release-android.yml), which validates scripts and version consistency, builds and signs the APK, verifies version metadata via `aapt2`, generates `release-metadata.json` with SHA-256, and publishes the GitHub Release.

> To enable release signing in CI, configure these secrets under **Settings → Secrets and variables → Actions**: `ANDROID_KEYSTORE_B64`, `ANDROID_KEYSTORE_PASS`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_ALIAS_PASS`.

## 📥 Download

Go to [Releases](https://github.com/qiuhaotc/TvFileExplorer/releases) to download the latest APK, or see [CHANGELOG.md](CHANGELOG.md) for release history.

## 🤝 Contributing

Issues and Pull Requests are welcome!

## 📄 License

MIT License
