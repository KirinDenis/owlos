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
| `BUILD.BAT`   | `build\owlscreen.dll` with Visual Studio 2022's C++ tools         |
| `build.sh`    | `build/libowlscreen.so` (on macOS `.dylib`) with the system's `cc` |

`Owlos.Render`'s build runs the one for its system when a C file is newer
than the library, and copies the library beside every program that draws.
`build\` is not in git.

The library draws one picture at a time - its working rows are static, as on
a controller - so `OwlScreen.cs` takes the calls in turn.
