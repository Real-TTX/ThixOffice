using System.Globalization;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;
using ThixShow.Core.Editing;
using ThixShow.Core.Model;

namespace ThixShow.Editor;

/// <summary>
/// The commands of Entwurf (designs, Foliengröße with Maximieren / Passend sicherstellen, Hintergrund), Übergänge (the gallery,
/// Effektoptionen, Dauer, Auf alle anwenden, Nächste Folie bei Mausklick / nach Zeit, Vorschau) and Animationen (the gallery by
/// Eingang / Hervorgehoben / Beenden / Animationspfade, Effektoptionen, Start, Dauer, Verzögerung, Animationsbereich, Vorschau).
/// </summary>
internal static class ShowDesignCommands
{
    /// <summary>The transitions of the gallery with PowerPoint's German names.</summary>
    public static IReadOnlyList<(string Id, string Label, TransitionKind Kind)> Transitions =>
    [
        ("none", T("Ohne", "None"), TransitionKind.None),
        ("cut", T("Schnitt", "Cut"), TransitionKind.Cut),
        ("fade", T("Verblassen", "Fade"), TransitionKind.Fade),
        ("push", T("Schieben", "Push"), TransitionKind.Push),
        ("wipe", T("Wischen", "Wipe"), TransitionKind.Wipe),
        ("split", T("Teilen", "Split"), TransitionKind.Split),
        ("uncover", T("Aufdecken", "Uncover"), TransitionKind.Uncover),
        ("cover", T("Bedecken", "Cover"), TransitionKind.Cover),
        ("zoom", "Zoom", TransitionKind.Zoom),
    ];

    /// <summary>Effektoptionen of a transition (the OOXML direction): Von rechts … for Schieben, Wischen, Bedecken, Aufdecken.</summary>
    public static IReadOnlyList<(string Id, string Label)> TransitionDirections =>
    [
        ("l", T("Von rechts", "From Right")), ("r", T("Von links", "From Left")), ("u", T("Von unten", "From Bottom")), ("d", T("Von oben", "From Top")),
    ];

    /// <summary>The animation gallery: Eingang, Hervorgehoben, Beenden, Animationspfade.</summary>
    public static IReadOnlyList<(string Group, AnimationPreset[] Presets)> AnimationGroups =>
    [
        (T("Eingang", "Entrance"), [AnimationPreset.Appear, AnimationPreset.Fade, AnimationPreset.FlyIn, AnimationPreset.FloatIn, AnimationPreset.Split, AnimationPreset.Wipe, AnimationPreset.Wheel, AnimationPreset.Zoom, AnimationPreset.GrowAndTurn]),
        (T("Hervorgehoben", "Emphasis"), [AnimationPreset.Pulse, AnimationPreset.Spin, AnimationPreset.GrowShrink, AnimationPreset.Transparency]),
        (T("Beenden", "Exit"), [AnimationPreset.Disappear, AnimationPreset.FadeOut, AnimationPreset.FlyOut, AnimationPreset.FloatOut, AnimationPreset.WipeOut, AnimationPreset.ZoomOut]),
        (T("Animationspfade", "Motion Paths"), [AnimationPreset.MotionLine]),
    ];

    public static IReadOnlyList<(string Id, string Label, AnimationDirection Direction)> AnimationDirections =>
    [
        ("bottom", T("Von unten", "From Bottom"), AnimationDirection.Bottom), ("left", T("Von links", "From Left"), AnimationDirection.Left),
        ("right", T("Von rechts", "From Right"), AnimationDirection.Right), ("top", T("Von oben", "From Top"), AnimationDirection.Top),
    ];

    public static IReadOnlyList<(string Id, string Label, AnimationTrigger Trigger)> AnimationStarts =>
    [
        ("click", T("Beim Klicken", "On Click"), AnimationTrigger.OnClick), ("with", T("Mit Vorherigen", "With Previous"), AnimationTrigger.WithPrevious), ("after", T("Nach Vorherigen", "After Previous"), AnimationTrigger.AfterPrevious),
    ];

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static void Add(OfficeWindow window, Func<ShowEditor?> editorOf, Action<string, Action<ShowEditor>> run)
    {
        var commands = window.Commands;
        bool HasSlide() => editorOf()?.Session.CurrentSlide is not null;
        bool HasShapes() => editorOf() is { } editor && !editor.Session.Selection.Shapes.IsEmpty;
        SlideTransition? Transition() => editorOf()?.Session.CurrentSlide?.Transition;

        // ===== Entwurf =====
        commands.Add(new OfficeValueCommand(ShowCommandIds.Design, T("Designs", "Themes"), OfficeValueKind.Choice,
            () => editorOf()?.Session.Presentation is { Masters.Count: > 0 } presentation ? BuiltInThemes.All.FirstOrDefault(design => design.Theme.Name == presentation.Masters[0].Theme.Name)?.Id : null,
            value => run("Design", editor =>
            {
                if (value is not null && BuiltInThemes.Find(value) is { } design)
                {
                    editor.Session.ApplyDesign(design);
                }
            }))
        {
            Icon = "palette", CanExecute = () => editorOf() is not null, Options = [.. BuiltInThemes.All.Select(design => design.Id)],
            Description = T("Gibt der Präsentation ein Design: Farben, Schriftarten, Hintergründe und Layouts.", "Gives the presentation a theme: colors, fonts, backgrounds and layouts."), Keywords = IsGerman ? ["thema", "vorlage", "farben"] : ["theme", "template", "colors"],
        });
        commands.Add(new OfficeCommand(ShowCommandIds.SlideSize, T("Foliengröße", "Slide Size"), () => Task.CompletedTask)
        {
            Icon = "orientation", CanExecute = () => editorOf() is not null, IsSearchable = false, Description = T("Standard (4:3), Breitbild (16:9) oder eine eigene Größe.", "Standard (4:3), Widescreen (16:9) or a size of your own."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.SlideSizeStandard, "Standard (4:3)", () => SetSizeAsync(window, editorOf(), SlideSize.Standard))
        {
            Icon = "orientation", CanExecute = () => editorOf() is not null, IsChecked = () => IsSize(editorOf(), SlideSize.Standard),
            Description = T("Folien im Format 4:3 (25,4 × 19,05 cm).", "Slides in the 4:3 format (25.4 × 19.05 cm)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.SlideSizeWidescreen, T("Breitbild (16:9)", "Widescreen (16:9)"), () => SetSizeAsync(window, editorOf(), SlideSize.Widescreen))
        {
            Icon = "orientation", CanExecute = () => editorOf() is not null, IsChecked = () => IsSize(editorOf(), SlideSize.Widescreen),
            Description = T("Folien im Format 16:9 (33,867 × 19,05 cm).", "Slides in the 16:9 format (33.867 × 19.05 cm)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.SlideSizeCustom, T("Benutzerdefinierte Foliengröße …", "Custom Slide Size …"), () => CustomSizeAsync(window, editorOf()))
        {
            Icon = "orientation", CanExecute = () => editorOf() is not null, Description = T("Legt Breite und Höhe der Folien in Zentimetern fest.", "Sets the width and height of the slides in centimeters."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.FormatBackground, T("Hintergrund formatieren", "Format Background"), OfficeValueKind.Color, () => editorOf()?.BackgroundColor,
            value => run(T("Hintergrund", "Background"), editor =>
            {
                editor.BackgroundColor = value;
                editor.Session.SetBackground(editor.SelectedSlideIds, ShowPalette.ToColorSpec(value) is { } color ? new Background(new SolidFill(color)) : null);
            }))
        {
            Icon = "fill", CanExecute = HasSlide, Description = T("Gibt den markierten Folien eine Hintergrundfarbe (Automatisch: die des Layouts).", "Gives the selected slides a background color (Automatic: the layout’s)."),
        });

        // ===== Übergänge =====
        commands.Add(new OfficeValueCommand(ShowCommandIds.Transition, T("Übergang", "Transition"), OfficeValueKind.Choice,
            () => Transition() is { } transition ? Transitions.FirstOrDefault(entry => entry.Kind == transition.Kind).Id ?? "none" : "none",
            value => run(T("Übergang", "Transition"), editor =>
            {
                var kind = Transitions.FirstOrDefault(entry => entry.Id == value).Kind;
                var current = editor.Session.CurrentSlide?.Transition;
                var transition = kind == TransitionKind.None
                    ? (current is { AdvanceAfterMs: not null } || current is { AdvanceOnClick: false } ? new SlideTransition(TransitionKind.None, AdvanceOnClick: current.AdvanceOnClick, AdvanceAfterMs: current.AdvanceAfterMs) : null)
                    : new SlideTransition(kind, current?.Direction, current?.DurationMs, AdvanceOnClick: current?.AdvanceOnClick ?? true, AdvanceAfterMs: current?.AdvanceAfterMs);
                editor.Session.SetTransition(editor.SelectedSlideIds, transition);
            }))
        {
            Icon = "transition", CanExecute = HasSlide, Options = [.. Transitions.Select(entry => entry.Id)],
            Description = T("Wählt, wie die Folie in der Bildschirmpräsentation erscheint.", "Chooses how the slide appears in the slide show."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.Transition + ".direction", T("Effektoptionen", "Effect Options"), OfficeValueKind.Choice,
            () => Transition()?.Direction ?? "l",
            value => run(T("Effektoptionen", "Effect Options"), editor =>
            {
                if (editor.Session.CurrentSlide?.Transition is { } transition)
                {
                    editor.Session.SetTransition(editor.SelectedSlideIds, transition with { Direction = value });
                }
            }))
        {
            Icon = "sliders", CanExecute = () => Transition()?.Kind is TransitionKind.Push or TransitionKind.Wipe or TransitionKind.Cover or TransitionKind.Uncover,
            Options = [.. TransitionDirections.Select(entry => entry.Id)], Description = T("Die Richtung des Übergangs.", "The direction of the transition."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.TransitionDuration, T("Dauer", "Duration"), OfficeValueKind.Number,
            () => Transition() is { } transition ? (transition.EffectiveDurationMs / 1000.0).ToString("0.##", Invariant) : "0",
            value => run(T("Dauer", "Duration"), editor =>
            {
                if (editor.Session.CurrentSlide?.Transition is { } transition && double.TryParse(value, NumberStyles.Float, Invariant, out var seconds))
                {
                    editor.Session.SetTransition(editor.SelectedSlideIds, transition with { DurationMs = (int)Math.Round(Math.Clamp(seconds, 0.01, 59) * 1000) });
                }
            }))
        {
            CanExecute = () => Transition() is { Kind: not TransitionKind.None }, Description = T("Wie lange der Übergang dauert (Sekunden).", "How long the transition takes (seconds)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.ApplyToAll, T("Auf alle anwenden", "Apply To All"), () => run(T("Auf alle anwenden", "Apply To All"), editor => editor.Session.ApplyTransitionToAll()))
        {
            Icon = "check-square", CanExecute = HasSlide, Description = T("Gibt allen Folien den Übergang und die Zeiten dieser Folie.", "Gives all slides the transition and timings of this slide."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.AdvanceOnClick, T("Bei Mausklick", "On Mouse Click"), () => run(T("Nächste Folie", "Advance Slide"), editor =>
        {
            var transition = editor.Session.CurrentSlide?.Transition ?? new SlideTransition(TransitionKind.None);
            editor.Session.SetTransition(editor.SelectedSlideIds, transition with { AdvanceOnClick = !transition.AdvanceOnClick });
        }))
        {
            Icon = "check", CanExecute = HasSlide, IsChecked = () => Transition()?.AdvanceOnClick ?? true,
            Description = T("Die nächste Folie kommt mit einem Mausklick.", "The next slide comes with a mouse click."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.AdvanceAfter, T("Nach", "After"), OfficeValueKind.Number,
            () => Transition()?.AdvanceAfterMs is { } after ? (after / 1000.0).ToString("0.##", Invariant) : "0",
            value => run(T("Nächste Folie", "Advance Slide"), editor =>
            {
                if (!double.TryParse(value, NumberStyles.Float, Invariant, out var seconds))
                {
                    return;
                }

                var transition = editor.Session.CurrentSlide?.Transition ?? new SlideTransition(TransitionKind.None);
                editor.Session.SetTransition(editor.SelectedSlideIds, transition with { AdvanceAfterMs = seconds <= 0 ? null : (int)Math.Round(Math.Min(seconds, 86399) * 1000) });
            }))
        {
            CanExecute = HasSlide, Description = T("Die nächste Folie kommt nach dieser Zeit (Sekunden; 0 = aus).", "The next slide comes after this time (seconds; 0 = off)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.PreviewTransition, T("Vorschau", "Preview"), () => editorOf()?.Preview())
        {
            Icon = "play", CanExecute = HasSlide, Description = T("Spielt den Übergang und die Animationen der Folie ab.", "Plays the transition and the animations of the slide."),
        });

        // ===== Animationen =====
        commands.Add(new OfficeValueCommand(ShowCommandIds.Animation, "Animation", OfficeValueKind.Choice,
            () => SelectedEffect(editorOf()) is { } effect ? AnimationPresets.PresetOf(effect.Effect)?.ToString() : "none",
            value => run("Animation", editor =>
            {
                var effects = EffectsOfSelection(editor);
                if (value == "none")
                {
                    foreach (var (index, _) in effects.OrderByDescending(entry => entry.Index))
                    {
                        editor.Session.RemoveAnimation(index);
                    }

                    return;
                }

                if (!Enum.TryParse<AnimationPreset>(value, out var preset))
                {
                    return;
                }

                if (effects.Count > 0)
                {
                    foreach (var (index, _) in effects)
                    {
                        editor.Session.ChangeAnimation(index, preset, editor.AnimationDirection);
                    }
                }
                else
                {
                    editor.Session.AddAnimation(preset, editor.AnimationDirection);
                }
            }))
        {
            Icon = "animation", CanExecute = HasShapes, Options = ["none", .. AnimationGroups.SelectMany(group => group.Presets).Select(preset => preset.ToString())],
            Description = T("Gibt den markierten Formen einen Effekt in der Bildschirmpräsentation.", "Gives the selected shapes an effect in the slide show."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.Animation + ".direction", T("Effektoptionen", "Effect Options"), OfficeValueKind.Choice,
            () => editorOf() is { } editor ? AnimationDirections.First(entry => entry.Direction == editor.AnimationDirection).Id : null,
            value => run(T("Effektoptionen", "Effect Options"), editor =>
            {
                editor.AnimationDirection = AnimationDirections.FirstOrDefault(entry => entry.Id == value).Direction;
                foreach (var (index, effect) in EffectsOfSelection(editor))
                {
                    if (AnimationPresets.PresetOf(effect) is { } preset)
                    {
                        editor.Session.ChangeAnimation(index, preset, editor.AnimationDirection);
                    }
                }
            }))
        {
            Icon = "sliders", CanExecute = () => SelectedEffect(editorOf()) is { } entry && AnimationPresets.PresetOf(entry.Effect) is AnimationPreset.FlyIn or AnimationPreset.FlyOut or AnimationPreset.Wipe or AnimationPreset.WipeOut or AnimationPreset.FloatIn or AnimationPreset.FloatOut,
            Options = [.. AnimationDirections.Select(entry => entry.Id)], Description = T("Die Richtung des Effekts.", "The direction of the effect."),
        });
        foreach (var (id, label, byParagraph) in new (string, string, bool)[] { (ShowCommandIds.Animation + ".asObject", T("Als ein Objekt", "As One Object"), false), (ShowCommandIds.Animation + ".byParagraph", T("Nach Absatz", "By Paragraph"), true) })
        {
            commands.Add(new OfficeCommand(id, label, () => run(label, editor =>
            {
                var effects = EffectsOfSelection(editor);
                if (effects.Count == 0 || AnimationPresets.PresetOf(effects[0].Effect) is not { } preset)
                {
                    return;
                }

                var trigger = effects[0].Effect.Trigger;
                editor.Session.Group(label, () =>
                {
                    foreach (var (index, _) in effects.OrderByDescending(entry => entry.Index))
                    {
                        editor.Session.RemoveAnimation(index);
                    }

                    if (byParagraph)
                    {
                        editor.Session.AddAnimationByParagraph(preset, editor.AnimationDirection, trigger);
                    }
                    else
                    {
                        editor.Session.AddAnimation(preset, editor.AnimationDirection, trigger);
                    }
                });
            }))
            {
                CanExecute = () => SelectedEffect(editorOf()) is not null,
                IsChecked = () => editorOf() is { } editor && EffectsOfSelection(editor).Any(entry => entry.Effect.ParagraphStart is not null) == byParagraph,
                IsSearchable = false,
                Description = byParagraph ? T("Jeder Absatz erscheint mit einem eigenen Klick.", "Each paragraph appears with a click of its own.") : T("Die ganze Form mit einem Effekt.", "The whole shape with one effect."),
            });
        }

        commands.Add(new OfficeValueCommand(ShowCommandIds.AnimationStart, "Start", OfficeValueKind.Choice,
            () => SelectedEffect(editorOf()) is { } entry ? AnimationStarts.First(start => start.Trigger == entry.Effect.Trigger).Label : null,
            value => run("Start", editor =>
            {
                var trigger = AnimationStarts.FirstOrDefault(start => start.Label == value || start.Id == value).Trigger;
                foreach (var (index, _) in EffectsOfSelection(editor))
                {
                    editor.Session.SetAnimationTiming(index, trigger: trigger);
                }
            }))
        {
            Icon = "play", CanExecute = () => SelectedEffect(editorOf()) is not null, Options = [.. AnimationStarts.Select(start => start.Label)],
            Description = T("Wann der Effekt beginnt: beim Klicken, mit dem vorherigen oder nach dem vorherigen.", "When the effect starts: on click, with the previous one or after the previous one."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.AnimationDuration, T("Dauer", "Duration"), OfficeValueKind.Number,
            () => SelectedEffect(editorOf()) is { } entry ? (entry.Effect.DurationMs / 1000.0).ToString("0.##", Invariant) : null,
            value => run(T("Dauer", "Duration"), editor =>
            {
                if (double.TryParse(value, NumberStyles.Float, Invariant, out var seconds))
                {
                    foreach (var (index, _) in EffectsOfSelection(editor))
                    {
                        editor.Session.SetAnimationTiming(index, durationMs: (int)Math.Round(Math.Clamp(seconds, 0.01, 59) * 1000));
                    }
                }
            }))
        {
            CanExecute = () => SelectedEffect(editorOf()) is not null, Description = T("Wie lange der Effekt dauert (Sekunden).", "How long the effect takes (seconds)."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.AnimationDelay, T("Verzögerung", "Delay"), OfficeValueKind.Number,
            () => SelectedEffect(editorOf()) is { } entry ? (entry.Effect.DelayMs / 1000.0).ToString("0.##", Invariant) : null,
            value => run(T("Verzögerung", "Delay"), editor =>
            {
                if (double.TryParse(value, NumberStyles.Float, Invariant, out var seconds))
                {
                    foreach (var (index, _) in EffectsOfSelection(editor))
                    {
                        editor.Session.SetAnimationTiming(index, delayMs: (int)Math.Round(Math.Clamp(seconds, 0, 59) * 1000));
                    }
                }
            }))
        {
            CanExecute = () => SelectedEffect(editorOf()) is not null, Description = T("Wie lange der Effekt nach seinem Start wartet (Sekunden).", "How long the effect waits after its start (seconds)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.AnimationPane, T("Animationsbereich", "Animation Pane"), () => editorOf()?.ToggleAnimationPane())
        {
            Icon = "list", CanExecute = HasSlide, IsChecked = () => editorOf()?.AnimationPaneVisible == true,
            Description = T("Zeigt die Effekte der Folie in ihrer Reihenfolge – zum Umordnen, Ändern und Entfernen.", "Shows the effects of the slide in their order – to reorder, change and remove them."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.PreviewAnimation, T("Vorschau", "Preview"), () => editorOf()?.Preview())
        {
            Icon = "play", CanExecute = () => editorOf()?.Session.CurrentSlide is { Timing: not null } or { Transition: not null },
            Description = T("Spielt die Animationen der Folie ab.", "Plays the animations of the slide."),
        });
    }

    /// <summary>The effects (index in the slide's sequence) of the selected shapes.</summary>
    public static IReadOnlyList<(int Index, AnimationEffect Effect)> EffectsOfSelection(ShowEditor editor)
    {
        var ids = editor.Session.Selection.Shapes.ToHashSet();
        var effects = editor.Session.CurrentSlide?.Timing?.MainSequence;
        if (effects is null || effects.Value.IsEmpty)
        {
            return [];
        }

        return [.. effects.Value.Select((effect, index) => (index, effect)).Where(entry => ids.Contains(entry.effect.ShapeId))];
    }

    private static (int Index, AnimationEffect Effect)? SelectedEffect(ShowEditor? editor) =>
        editor is null ? null : EffectsOfSelection(editor) is { Count: > 0 } effects ? effects[0] : null;

    private static bool IsSize(ShowEditor? editor, SlideSize size) =>
        editor?.Session.Presentation.SlideSize is { } current && current.Width == size.Width && current.Height == size.Height;

    /// <summary>A new slide size: PowerPoint's question whether the content is maximized or made to fit.</summary>
    private static async Task SetSizeAsync(OfficeWindow window, ShowEditor? editor, SlideSize size)
    {
        if (editor is null || IsSize(editor, size))
        {
            return;
        }

        var answer = await QuestionDialog.AskAsync(window, T("Foliengröße", "Slide Size"),
            T("Sie skalieren auf eine neue Foliengröße. Möchten Sie die Größe Ihres Inhalts maximieren oder ihn so skalieren, dass er auf die neue Folie passt?", "You are scaling to a new slide size. Do you want to maximize the size of your content or scale it down to make sure it fits on the new slide?"),
            new DialogChoice(T("Passend skalieren", "Ensure Fit"), "check", "MatButton.Primary", IsDefault: true),
            new DialogChoice(T("Maximieren", "Maximize"), "zoom-in"),
            new DialogChoice(T("Abbrechen", "Cancel"), "x", IsCancel: true));
        if (answer is 0 or 1)
        {
            await editor.RunAsync(T("Foliengröße", "Slide Size"), () => editor.Session.SetSlideSize(size, answer == 0 ? SlideScaleMode.Fit : SlideScaleMode.Maximize));
        }
    }

    /// <summary>Benutzerdefinierte Foliengröße: width × height in cm (1–142 cm, PowerPoint's range).</summary>
    private static async Task CustomSizeAsync(OfficeWindow window, ShowEditor? editor)
    {
        if (editor is null)
        {
            return;
        }

        var current = editor.Session.Presentation.SlideSize;
        var german = IsGerman ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.InvariantCulture;
        var text = $"{Units.EmuToCentimeters(current.Width).ToString("0.##", german)} x {Units.EmuToCentimeters(current.Height).ToString("0.##", german)}";
        string? error = null;
        while (true)
        {
            var answer = await TextInputDialog.AskAsync(window, T("Foliengröße", "Slide Size"), T("Breite x Höhe (cm)", "Width x height (cm)"), text, "OK", error);
            if (answer is null)
            {
                return;
            }

            var parts = answer.Split(['x', 'X', '×'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, german, out var width) && double.TryParse(parts[1], NumberStyles.Float, german, out var height)
                && width is >= 1 and <= 142 && height is >= 1 and <= 142)
            {
                await SetSizeAsync(window, editor, new SlideSize(Units.CentimetersToEmu(width), Units.CentimetersToEmu(height), "custom"));
                return;
            }

            (text, error) = (answer, T("Geben Sie Breite und Höhe zwischen 1 und 142 cm ein, z. B. „25,4 x 19,05“.", "Enter a width and height between 1 and 142 cm, e.g. “25.4 x 19.05”."));
        }
    }
}
