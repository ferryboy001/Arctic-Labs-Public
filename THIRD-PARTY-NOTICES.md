# Component credits and licensing

Hearthstone Maccess is an independent accessibility mod. This inventory identifies the components used by the project. Each component retains its own terms. No project-wide license has been granted for this snapshot.

## Inherited code and resources

The [Hearthstone Access team](https://github.com/HearthstoneAccess/HearthstoneAccess) created the original screen reader mod. Maccess carries forward its wording, key assignments, screen behavior and portions of its match and collection logic through the earlier Mac port. The project also drew on the [community development tools](https://github.com/antonshusharin/DevTools).

The original author [describes the patch as open source](https://hearthstoneaccess.github.io/under-the-hood-patch-day.html). We could not verify specific redistribution terms for the inherited code and wording. Confirm the applicable terms with the rights holders before publishing a source distribution.

The local build uses Hearthstone and Unity assemblies as references. It copies the Hearthstone Access message catalog and sound cues from the installed game when making installers. These files are excluded from this source snapshot. Verify permissions for those assets separately before distributing installer packages.

## Toolchain and dependencies

- The patcher references [Mono.Cecil 0.11.6](https://www.nuget.org/packages/Mono.Cecil/0.11.6) by Jb Evain and [Microsoft.ILVerification 8.0.0](https://www.nuget.org/packages/Microsoft.ILVerification/8.0.0) by Microsoft. The package metadata lists the MIT license for each.
- The mod and Windows projects use [Microsoft.NETFramework.ReferenceAssemblies 1.0.3](https://www.nuget.org/packages/Microsoft.NETFramework.ReferenceAssemblies/1.0.3) at build time.
- The patcher packages a self-contained .NET runtime. When distributing binaries, retain the licenses and notices for the exact packages and runtime used. The [.NET runtime repository](https://github.com/dotnet/runtime) provides versioned license and third-party notice files.
- Windows speech uses the [boz700908 Tolk fork](https://github.com/boz700908/tolk/tree/add14ac4bcf6d13867c645b6535f14f65f39c3f2) and its accompanying `SAAPI64.dll` and `nvdaControllerClient64.dll`. The [Windows build instructions](rewrite/README.md#windows-speech-libraries) identify the build inputs. See the release's license files and the terms for the included helpers before distributing builds.

## Mac background helper

The [Mac builder](rewrite/app/make-app.sh) compiles [stub.c](rewrite/app/stub/stub.c) for both the installer and the background helper. It packages the helper with its [bundle metadata](rewrite/app/src/helper/Info.plist) and [launch script](rewrite/app/src/helper/launch.sh). The helper runs [the update script](rewrite/app/src/main/keep-mod-installed.sh) installed beside it.
