# Source

- `Plugin/`: the plugin (C#, .NET Framework 4.8).
- `Shaders/`: the Unity 2019.4.18f1 project for the paint shaders. Build with
  `Unity.exe -batchmode -quit -projectPath source/Shaders -executeMethod BuildBundle.Build`;
  the bundles appear in `Shaders/Bundles` and belong in `GameData/LiveryStudio/Shaders`.
- `package.ps1`: builds the release ZIP into `dist/`:

      .\source\package.ps1 -Version 1.0.0 -KSP 'C:\path\to\Kerbal Space Program'
