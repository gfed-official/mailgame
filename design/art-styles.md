# Art style prototypes

Three possible looks for the characters and props, next to today's. Nothing changes unless you ask
for a look: without `--art` the game draws what it always has.

| Look | What it is |
| --- | --- |
| `storybook` | Smooth, sculpted people with cloth, belts and boots |
| `carved` | Low poly, like painted wooden figures |
| `inked` | Big-headed cartoon figures with outlines and two-tone shading |

Build first (`dotnet build PerformativeMail.sln`), then, with your Godot 4.7.2 .NET executable:

- **Compare them:** `godot --path . res://scenes/ArtLab.tscn`. Keys 1 to 4 switch looks (1 is today's),
  drag turns the view, the wheel zooms, Space stops or starts the walking, Esc quits.
  Add `-- --out=DIR` to save the same pictures of every look and quit.
- **Play with one:** `godot --path . -- --art=storybook` (or `carved`, `inked`). Each player picks their
  own; it changes only what that player sees.

In the game only other carriers, raiders and archers have new bodies so far. The mailbox, parcels, tree and
cottage are only in ArtLab. The models are built in code, with no asset files, in
`src/Client/Presentation/ArtStyles.cs` and `Sculpt.cs`. Their effect on frame rate has not been measured.
