# Art styles

Three looks for the characters and props, next to today's (Classic). Each player can pick the one their
own mail carrier has, and everybody else sees it.

| Look | What it is |
| --- | --- |
| `storybook` | Smooth, sculpted people with cloth, belts and boots |
| `carved` | Low poly, like painted wooden figures |
| `inked` | Big-headed cartoon figures with outlines and two-tone shading |

Build first (`dotnet build PerformativeMail.sln`), then, with your Godot 4.7.2 .NET executable:

- **Compare them:** `godot --path . res://scenes/ArtLab.tscn`. Keys 1 to 4 switch looks (1 is today's),
  drag turns the view, the wheel zooms, Space stops or starts the walking, Esc quits.
  Add `-- --out=DIR` to save the same pictures of every look and quit.
- **Pick your carrier:** `godot --path . -- --menu`, then Profile: Style, Uniform and Cap, with a preview.
  In the Lobby, `/` changes the style, `U` the uniform and `J` the cap.
- **See everybody in one:** `godot --path . -- --art=storybook` (or `carved`, `inked`) draws the raiders, the
  archers and every carrier who kept Classic in that look, on your screen only.

Only carriers, raiders and archers have new bodies so far. You see your own carrier only in Profile. The mailbox, parcels, tree and
cottage are only in ArtLab. The models are built in code, with no asset files, in
`src/Client/Presentation/ArtStyles.cs` and `Sculpt.cs`. Their effect on frame rate has not been measured.
