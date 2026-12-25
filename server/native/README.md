# owlscreen

The controllers' own screen drawing as a library for the server
(docs/ARCHITECTURE.md, sections 8 and 11.2): `owlscreen.c` reads a picture's
bytes - what `Owlos.Render/PictureBytes.cs` writes, laid out at the top of
`owlscreen.c` - into `owl_screen`'s picture and draws it whole with
`firmware/components/owl_gfx` and `owl_screen`, the same files a controller
builds. The server's painter (`Owlos.Render/NativeScreenPainter.cs`) brings
the drawing down to the frame's palette and packs it.

| File          | What it is                                                        |
|---------------|-------------------------------------------------------------------|
| `owlscreen.c` | the picture's bytes read, the picture drawn: `owlscreen_draw`     |
| `BUILD.BAT`   | `owlscreen.dll` with Visual Studio 2022's C++ tools, for x64        |
| `build.sh`    | `libowlscreen.so` (on macOS `.dylib`) with the system's `cc`, or `$CC` |

`Owlos.Render`'s build runs the one for the system the server is built for -
its RuntimeIdentifier (`dotnet publish -r linux-arm64`), else this machine -
when a C file is newer than the library, makes the library in a folder of
that system (`build\win-x64\owlscreen.dll`, `build/linux-arm64/libowlscreen.so`)
and copies it beside every program that draws. The library is built on the
system it is for: a build or publish for Linux on Windows stops and says so,
never with a library for the wrong system, and so does one for another
processor - on Linux or macOS that one goes with `CC` set to a C compiler
for it (`CC=aarch64-linux-gnu-gcc`). So the server is published on the
machine it runs on, or on one of the same system. `build\` is not in git.

The library draws one picture at a time - its working rows are static, as on
a controller - so `OwlScreen.cs` takes the calls in turn.
