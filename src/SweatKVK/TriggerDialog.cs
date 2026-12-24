namespace SweatKVK;

/// <summary>Everything about one trigger: what its row shows, and what doesn't fit there. Changes count at once.</summary>
sealed class TriggerDialog : SectionDialog
{
    const int UsualRepeat = 10;

    readonly Trigger _trigger;
    readonly Action _changed;
    readonly List<Action> _commits = new(), _refreshes = new();

    /// <param name="changed">Called after every change.</param>
    /// <param name="play">Plays the trigger's sound.</param>
    public TriggerDialog(Trigger trigger, Action changed, Action play) : base("Rule settings", 440)
    {
        (_trigger, _changed) = (trigger, changed);

        var hold = Slide("Hold time", 0, 15, 1, () => trigger.HoldFor, v => trigger.HoldFor = v, v => $"{v} s", "Minimum time the condition must hold");
        var every = Slide("Interval", 1, 60, 1, () => trigger.RepeatEvery ?? UsualRepeat, v => trigger.RepeatEvery = v, v => $"{v} s", "Time between repeats");
        var plays = new SelectBox { Size = new Size(240, 30), Margin = new Padding(0, 3, 8, 3), Anchor = AnchorStyles.Left, AccessibleName = "Repeat" };
        plays.Picked += () =>
        {
            Commit();
            (trigger.RepeatEvery, trigger.Loop, trigger.EveryMiss) = (plays.Index == 1 ? trigger.RepeatEvery ?? UsualRepeat : null, plays.Index == 2, plays.Index == 3);
            Changed();
        };
        _refreshes.Add(() =>
        {
            var choices = new[] { "Off", "Interval", "Loop", "Every miss" };
            plays.SetItems(trigger.CanCountMisses ? choices : choices[..3], trigger.PerMiss ? 3 : trigger.Loop ? 2 : trigger.RepeatEvery != null ? 1 : 0);
            hold.Visible = !trigger.PerMiss;
            every.Visible = plays.Index == 1;
        });
        Section("Condition", "",
            Line(List(TriggerTable.When, 170), List(TriggerTable.Is, 90), Box(TriggerTable.Value)),
            Line(Caption("Start"), Box(TriggerTable.After), Caption("End", 44), Box(TriggerTable.Before)),
            hold, Line(Caption("Repeat"), plays), every);

        var say = Input("Text", 290, () => trigger.Say, text => { if (text.Trim() != "") trigger.Say = text.Trim(); });
        say.MaxLength = 100;
        var voice = Line(Caption("Text"), say);
        var pitch = Slide("Pitch", -12, 12, 1, () => trigger.Pitch, v => trigger.Pitch = v, v => v == 0 ? "normal" : v.ToString("+0;-0"), "Also changes speed", play);
        var times = Slide("Count", 1, 10, 1, () => trigger.Times, v => trigger.Times = v, v => $"{v}\u00D7", "Plays in a row", play);
        _refreshes.Add(() =>
        {
            times.Visible = !(trigger.Loop && AlertSound.IsFile(trigger)); // goes round anyway
            voice.Visible = trigger.Sound == AlertSound.Voice;
            pitch.Visible = AlertSound.IsBuiltIn(trigger.Sound); // files play as they are
        });
        Section("Sound", "",
            Line(List(TriggerTable.Sound, 200), Theme.Button("\u25B6  Preview", () => { Commit(); play(); })),
            voice, pitch, times,
            Slide("Volume", 0, 100, 5, () => trigger.Volume, v => trigger.Volume = v, v => $"{v}%", "Relative to main volume", play));

        AddClose();
        ShowAll();
        FormClosing += (_, _) => Commit();

        // Clicking beside a box leaves it, as in the main window.
        void LeaveOnClick(Control control)
        {
            if (control is Form or Panel or Label) control.MouseDown += (_, _) => { Commit(); ActiveControl = null; };
            if (control is Form or Panel) foreach (Control child in control.Controls) LeaveOnClick(child);
        }
        LeaveOnClick(this);
    }

    void ShowAll() { foreach (var refresh in _refreshes) refresh(); }

    void Changed()
    {
        ShowAll();
        _changed();
    }

    /// <summary>Takes over what is typed in the boxes.</summary>
    void Commit()
    {
        foreach (var commit in _commits) commit();
    }

    static Label Caption(string text, int width = 70)
    {
        var label = Theme.Label(text, Theme.Muted);
        (label.AutoSize, label.Size, label.TextAlign) = (false, new Size(width, 26), ContentAlignment.MiddleLeft);
        return label;
    }

    SelectBox List(int column, int width)
    {
        var box = new SelectBox { Size = new Size(width, 30), Margin = new Padding(0, 3, 8, 3), Anchor = AnchorStyles.Left, AccessibleName = column == TriggerTable.When ? "Metric" : column == TriggerTable.Is ? "Condition" : "Sound" };
        void Show()
        {
            var (items, selected) = TriggerTable.Choices(_trigger, column);
            box.SetItems(items, selected);
            if (column == TriggerTable.Sound && selected <= 0) box.Text = TriggerTable.SoundName(_trigger); // a file, or a sound that is no longer in the list
        }
        box.Picked += () =>
        {
            Commit();
            if (!TriggerTable.Choose(_trigger, column, box.Index, this)) { Show(); return; }
            Changed();
            if (column == TriggerTable.Sound) Heard?.Invoke();
        };
        _refreshes.Add(Show);
        return box;
    }

    /// <summary>Raised when another sound was picked.</summary>
    public event Action? Heard;

    TextBox Box(int column) => Input(column == TriggerTable.Value ? "Value" : column == TriggerTable.After ? "Start" : "End", 80,
        () => TriggerTable.Shown(_trigger, column) is { Placeholder: false } shown ? shown.Text : "", text => TriggerTable.Type(_trigger, column, text),
        column == TriggerTable.Before ? TriggerTable.WholeRun : "");

    TextBox Input(string name, int width, Func<string> get, Action<string> set, string placeholder = "")
    {
        var box = new TextBox
        {
            Width = width, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, ForeColor = Theme.Text, PlaceholderText = placeholder,
            AccessibleName = name, Margin = new Padding(0, 5, 12, 3), Anchor = AnchorStyles.Left,
        };
        void Take()
        {
            if (box.Text == get()) return;
            set(box.Text);
            Changed(); // also shows what was understood
        }
        _refreshes.Add(() => { if (box.Text != get()) box.Text = get(); });
        _commits.Add(Take);
        box.Leave += (_, _) => Take();
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Take();
            ActiveControl = null;
        };
        return box;
    }

    FlowLayoutPanel Slide(string name, int from, int to, int step, Func<int> get, Action<int> set, Func<int, string> show, string tip, Action? released = null)
    {
        var slider = new Slider(from, to, step) { Size = new Size(240, 24), Margin = new Padding(0, 4, 10, 4), Anchor = AnchorStyles.Left, AccessibleName = name };
        var text = Theme.Label();
        bool showing = false;
        void Show() { showing = true; slider.Value = get(); text.Text = show(slider.Value); showing = false; }
        slider.Moved += () =>
        {
            if (showing) return;
            set(slider.Value);
            text.Text = show(slider.Value);
            _changed();
        };
        if (released != null) slider.MouseUp += (_, _) => released();
        _refreshes.Add(Show);
        var label = Caption(name);
        Tips.SetToolTip(label, tip);
        Tips.SetToolTip(slider, tip);
        return Line(label, slider, text);
    }
}
