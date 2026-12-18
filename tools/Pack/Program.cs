// SPDX-License-Identifier: GPL-3.0-or-later
// Packaging for releases. Runs on any OS.
//
//   dotnet run --project tools/Pack -- mac-app <publish dir> <skills dir> <output dir> <version>
//       Turns a `dotnet publish -r osx-arm64` folder into AgentAssistant.app (the CLI and the skill
//       go inside the bundle) and agent-assistant-macos-arm64.zip.
//   dotnet run --project tools/Pack -- zip <source dir> <output.zip>
//       Zips a folder, storing Unix permissions (0755 for executables).
//
// The bundle is unsigned: install.sh signs it ad hoc on the Mac (Apple Silicon refuses to run
// unsigned executables).
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

string[] executables = { "AgentAssistant", "assistant-notify", "createdump" };

switch (args.FirstOrDefault())
{
    case "mac-app" when args.Length == 5:
        return MacApp(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), args[4]);
    case "zip" when args.Length == 3:
        Zip(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), includeRootFolder: false);
        Console.WriteLine(Path.GetFullPath(args[2]));
        return 0;
    default:
        Console.Error.WriteLine("usage: Pack mac-app <publish dir> <skills dir> <output dir> <version>\n       Pack zip <source dir> <output.zip>");
        return 2;
}

int MacApp(string publish, string skills, string output, string version)
{
    string app = Path.Combine(output, "AgentAssistant.app");
    if (Directory.Exists(app)) Directory.Delete(app, recursive: true);
    CopyTree(publish, Path.Combine(app, "Contents", "MacOS"), skipPdb: true);
    CopyTree(skills, Path.Combine(app, "Contents", "Resources", "skills"), skipPdb: false);

    File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>CFBundleName</key><string>AgentAssistant</string>
          <key>CFBundleDisplayName</key><string>Agent Assistant</string>
          <key>CFBundleIdentifier</key><string>com.agentassistant.app</string>
          <key>CFBundleVersion</key><string>{version}</string>
          <key>CFBundleShortVersionString</key><string>{version}</string>
          <key>CFBundleExecutable</key><string>AgentAssistant</string>
          <key>CFBundlePackageType</key><string>APPL</string>
          <key>LSMinimumSystemVersion</key><string>12.0</string>
          <key>LSUIElement</key><true/>
          <key>NSHighResolutionCapable</key><true/>
        </dict>
        </plist>

        """);

    string zip = Path.Combine(output, "agent-assistant-macos-arm64.zip");
    Zip(app, zip, includeRootFolder: true);
    Console.WriteLine(app);
    Console.WriteLine(zip);
    return 0;
}

static void CopyTree(string from, string to, bool skipPdb)
{
    foreach (var src in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
    {
        if (skipPdb && src.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
        var dst = Path.Combine(to, Path.GetRelativePath(from, src));
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.Copy(src, dst, overwrite: true);
    }
}

void Zip(string source, string zipPath, bool includeRootFolder)
{
    string baseDir = includeRootFolder ? Path.GetDirectoryName(source)! : source;
    string Rel(string path) => Path.GetRelativePath(baseDir, path).Replace('\\', '/');
    static int Mode(int unixMode) => unchecked(unixMode << 16);

    File.Delete(zipPath);
    using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
    var dirs = Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories);
    if (includeRootFolder) dirs = dirs.Prepend(source);
    foreach (var dir in dirs.Order(StringComparer.Ordinal))
        zip.CreateEntry(Rel(dir) + "/").ExternalAttributes = Mode(0x4000 | 0b111_101_101); // directory, 0755
    foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
    {
        bool exec = executables.Contains(Path.GetFileName(file)) || file.EndsWith(".dylib", StringComparison.Ordinal)
                    || file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        zip.CreateEntryFromFile(file, Rel(file), CompressionLevel.Optimal)
           .ExternalAttributes = Mode(0x8000 | (exec ? 0b111_101_101 : 0b110_100_100)); // file, 0755 / 0644
    }
}
