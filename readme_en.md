# 📺 TvFileExplorer — Android TV File Manager

[中文](readme.md)

A native **.NET for Android** file manager designed for Android TV / TV boxes, fully optimized for remote control D-pad navigation.

## ✨ Features

- 📁 **File Browsing & Management** — Browse internal storage and SD card files; support copy, move, delete, rename and more
- 🖼️ **File Preview** — Preview images, videos, audio and other common formats
- 🌐 **Network Share (SMB)** — Browse and manage files on LAN SMB shares
- 📦 **APK Installer** — Install local APK files
- 🎮 **TV Remote Optimized** — Perfect D-pad navigation with friendly focus management
- 🎨 **Dark Mode** — Light/Dark theme support

## 🏗️ Architecture

| Layer | Technology | Description |
|-------|------------|-------------|
| UI | Android XML Layouts + Activity | Native focus management, TV adaptation |
| MVVM | CommunityToolkit.Mvvm | Source generator, AOT friendly |
| DI | Microsoft.Extensions.DependencyInjection | Built-in .NET DI container |
| SMB | SMBLibrary | Pure C# SMB client |
| Video | Android Media3 (ExoPlayer) | Google recommended |
| Image | Glide | Standard Android image loading |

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
dotnet publish -c Release -f net10.0-android /p:AndroidPackageFormat=apk
```

## 📥 Download

Go to [Releases](https://github.com/qiuhaotc/TvFileExplorer/releases) to download the latest APK.

## 🤝 Contributing

Issues and Pull Requests are welcome!

## 📄 License

MIT License
