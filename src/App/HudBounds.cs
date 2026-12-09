using System.Collections.Generic;
using Godot;

namespace PerformativeMail.App
{
    /// <summary>
    /// The smokes' screen check for the whole UI: every visible control lies inside the screen, so a new panel or a longer
    /// line cannot run off it unseen. A label cannot outgrow its own box (Godot keeps a control at least its minimum size),
    /// so text that is too long shows up here as its box, or a box around it, leaving the screen.
    /// </summary>
    public sealed class HudBounds
    {
        private readonly HashSet<string> _reported = new HashSet<string>();

        /// <summary>Adds a failure for each visible control under <paramref name="root"/> off the screen (1 px slack), once per control.</summary>
        public void Check(Node root, List<string> failures)
        {
            var screen = root.GetViewport().GetVisibleRect();
            foreach (var (path, failure) in OffScreen(root, root, screen, new List<(string, string)>()))
                if (_reported.Add(path)) failures.Add(failure);
        }

        private static List<(string Path, string Failure)> OffScreen(Node root, Node node, Rect2 screen, List<(string, string)> found)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is CanvasItem item && !item.IsVisibleInTree()) continue;
                if (child is Control control)
                {
                    var rect = control.GetGlobalRect();
                    if (rect.Size.X > 0f && rect.Size.Y > 0f && !screen.Grow(1f).Encloses(rect))
                    {
                        string path = root.GetPathTo(control);
                        found.Add((path, $"HUD {path} at ({rect.Position.X:0}, {rect.Position.Y:0}, {rect.Size.X:0}, {rect.Size.Y:0}) runs off the "
                            + $"{screen.Size.X:0}x{screen.Size.Y:0} screen{WidestWords(control)}"));
                        continue;
                    }
                    // What a clipping control holds is cut to it, and it was just checked.
                    if (control.ClipContents) continue;
                }
                OffScreen(root, child, screen, found);
            }
            return found;
        }

        /// <summary>The words of the visible label in or under the control that needs the most width: the line that stretched it.</summary>
        private static string WidestWords(Control control)
        {
            string words = Words(control);
            float width = words.Length > 0 ? control.GetCombinedMinimumSize().X : -1f;
            foreach (var child in control.GetChildren())
                if (child is Control { Visible: true } c && WidestWords(c) is { Length: > 0 } w && c.GetCombinedMinimumSize().X > width)
                    (words, width) = (w, c.GetCombinedMinimumSize().X);
            return words;
        }

        private static string Words(Control control)
        {
            string text = control switch
            {
                Label label => label.Text,
                RichTextLabel rich => rich.GetParsedText(),
                Button button => button.Text,
                _ => "",
            };
            text = text.Replace("\n", " / ");
            return text.Length == 0 ? "" : $": \"{(text.Length > 80 ? text.Substring(0, 77) + "..." : text)}\"";
        }
    }
}
