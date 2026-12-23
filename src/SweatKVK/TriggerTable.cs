using System.Globalization;
using System.Text.RegularExpressions;

namespace SweatKVK;

/// <summary>The editable table of triggers. Changes go straight into the list it was given.</summary>
public class TriggerTable : DataGridView
{
    static readonly (Metric Metric, string Name, string Unit, bool Above, double Value)[] Metrics =
    {
        (Metric.SpmPercentOfBest, "% of best SPM", "%", false, 85),
        (Metric.Spm, "SPM", "", false, 800),
        (Metric.Accuracy, "Accuracy", "%", false, 85),
        (Metric.Misses, "Misses", "", true, 5),
        (Metric.KillsPerSecond, "Kills per second", "", false, 1),
        (Metric.TimeToKill, "Average TTK", " s", true, 1),
    };
    static readonly string[] Sides = { "below", "above" };
    public const string WholeRun = "run end";
    const string ChooseFile = "Choose a file...";

    public const int On = 0, When = 1, Is = 2, Value = 3, After = 4, Before = 5, Sound = 6, Play = 7, More = 8, Gap = 9, Delete = 10;

    List<Trigger> _triggers = new();
    Point _hot = new(-1, -1); // column and row under the mouse
    DateTime _listClosed;
    Point _listCell;
    bool _showing;

    public event Action? Changed;
    public event Action<Trigger>? PlaySound;
    /// <summary>Asks for the window with all of a trigger's settings.</summary>
    public event Action<Trigger>? ShowMore;

    readonly Font _icons = new("Segoe MDL2 Assets", 10f);

    public TriggerTable()
    {
        DoubleBuffered = true;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = AllowUserToResizeColumns = AllowUserToOrderColumns = false;
        RowHeadersVisible = false;
        MultiSelect = false;
        SelectionMode = DataGridViewSelectionMode.CellSelect;
        EditMode = DataGridViewEditMode.EditOnEnter; // one click to type
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        ScrollBars = ScrollBars.Vertical;
        BackgroundColor = GridColor = Theme.Panel;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        EnableHeadersVisualStyles = false;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersDefaultCellStyle = new() { BackColor = Theme.Panel, ForeColor = Theme.Muted, SelectionBackColor = Theme.Panel };
        DefaultCellStyle = new() { BackColor = Theme.Panel, ForeColor = Theme.Text, SelectionBackColor = Theme.Panel, SelectionForeColor = Theme.Text };

        Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "On", FillWeight = 34 });
        foreach (var (name, weight) in new[] { ("When", 134), ("Is", 76), ("Value", 62), ("From", 62), ("Until", 70), ("Sound", 150), ("", 32), ("", 32), ("", 12), ("", 34) })
            Columns.Add(new DataGridViewTextBoxColumn { CellTemplate = new FieldCell(), HeaderText = name, FillWeight = weight, ReadOnly = name is "When" or "Is" or "Sound" or "" });
        foreach (DataGridViewColumn column in Columns)
        {
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.HeaderCell.Style.Padding = new Padding(column.Index == On ? 0 : 4, 0, 0, 0);
        }
        Columns[After].ToolTipText = "Seconds into the run from which it can play";
        Columns[Before].ToolTipText = "Seconds into the run after which it no longer plays. Leave empty for the whole run";
        Columns[Play].ToolTipText = "Hear the sound";
        Columns[More].ToolTipText = "All settings of this trigger: repeating, pitch, volume and more";
        Columns[Delete].ToolTipText = "Delete this trigger";
        ShowCellToolTips = true;
    }

    /// <summary>Shows another list of triggers and edits that one from now on.</summary>
    public void Edit(List<Trigger> triggers)
    {
        if (triggers == _triggers) return;
        EndEdit();
        _triggers = triggers;
        Rows.Clear();
        foreach (var trigger in triggers) AddRow(trigger);
        CurrentCell = null;
        Invalidate();
    }

    /// <summary>Lights up a trigger's row for a moment.</summary>
    public async void Flash(Trigger trigger)
    {
        if (RowOf(trigger) is not { } row) return;
        row.DefaultCellStyle.BackColor = row.DefaultCellStyle.SelectionBackColor = Theme.Fired;
        await Task.Delay(2000);
        if (!IsDisposed) row.DefaultCellStyle.BackColor = row.DefaultCellStyle.SelectionBackColor = Color.Empty;
    }

    public void AddTrigger()
    {
        // Start from a different sound than the others, so that they can be told apart.
        var sound = AlertSound.Names.FirstOrDefault(n => _triggers.All(t => t.Sound != n)) ?? AlertSound.Names[0];
        var trigger = new Trigger { Sound = sound, Times = AlertSound.UsualTimes(sound) };
        _triggers.Add(trigger);
        AddRow(trigger);
        FirstDisplayedScrollingRowIndex = RowCount - 1;
        Invalidate();
        Changed?.Invoke();
    }

    // Types inside the drawn box instead of covering it.
    class FieldCell : DataGridViewTextBoxCell
    {
        public override Rectangle PositionEditingPanel(Rectangle cellBounds, Rectangle cellClip, DataGridViewCellStyle cellStyle,
            bool singleVerticalBorderAdded, bool singleHorizontalBorderAdded, bool isFirstDisplayedColumn, bool isFirstDisplayedRow)
        {
            var table = (TriggerTable)DataGridView!;
            var field = table.FieldIn(cellBounds);
            int side = table.LogicalToDeviceUnits(7), height = (cellStyle.Font ?? table.Font).Height;
            table.EditingPanel.Bounds = new Rectangle(field.X + side, field.Y + (field.Height - height) / 2, field.Width - side * 2, height);
            return new Rectangle(Point.Empty, table.EditingPanel.Size);
        }
    }

    protected override bool ShowFocusCues => false; // the boxes show it themselves

    DataGridViewRow? RowOf(Trigger trigger) => Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag == trigger);

    static bool IsList(int column) => column is When or Is or Sound;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RowTemplate.Height = LogicalToDeviceUnits(36);
        ColumnHeadersHeight = LogicalToDeviceUnits(32);
        foreach (DataGridViewRow row in Rows) row.Height = RowTemplate.Height;
    }

    void AddRow(Trigger trigger)
    {
        int index = Rows.Add();
        Rows[index].Tag = trigger;
        ShowRow(Rows[index]);
    }

    void ShowRow(DataGridViewRow row)
    {
        var trigger = (Trigger)row.Tag!;
        _showing = true;
        row.Cells[On].Value = trigger.Enabled;
        row.Cells[When].Value = Metrics.First(m => m.Metric == trigger.Metric).Name;
        row.Cells[Is].Value = Sides[trigger.Above ? 1 : 0];
        row.Cells[Value].Value = trigger.Value.ToString("0.###");
        row.Cells[After].Value = trigger.After.ToString();
        row.Cells[Before].Value = trigger.Before?.ToString() ?? "";
        row.Cells[Sound].Value = SoundName(trigger) + (trigger.Times > 1 ? $" \u00D7{trigger.Times}" : "");
        _showing = false;
    }

    /// <summary>Shows a trigger that was changed elsewhere.</summary>
    public void ShowAgain(Trigger trigger)
    {
        if (RowOf(trigger) is not { } row) return;
        ShowRow(row);
        InvalidateRow(row.Index);
    }

    public static string SoundName(Trigger trigger) => trigger.Sound == AlertSound.Voice ? $"\u201C{trigger.Say}\u201D"
        : AlertSound.IsBuiltIn(trigger.Sound) ? trigger.Sound
        : Path.GetFileName(trigger.Sound) + (File.Exists(Settings.SoundPath(trigger.Sound)) ? "" : " (missing)");

    /// <summary>What a box shows while it isn't being typed in, and whether that only stands in for an empty box.</summary>
    public (string Text, bool Placeholder) Shown(int row, int column) =>
        column is Value or After or Before ? Shown((Trigger)Rows[row].Tag!, column) : (Rows[row].Cells[column].Value?.ToString() ?? "", false);

    /// <summary>The same for the boxes that are typed in.</summary>
    public static (string Text, bool Placeholder) Shown(Trigger trigger, int column)
    {
        return column switch
        {
            Value => (trigger.Value.ToString("#,0.###") + Metrics.First(m => m.Metric == trigger.Metric).Unit, false),
            After => ($"{trigger.After} s", false),
            _ => trigger.Before is { } before ? ($"{before} s", false) : (WholeRun, true),
        };
    }

    // ---- Lists to pick from

    /// <summary>What a list cell offers, and which of them is chosen now.</summary>
    public static (string[] Items, int Selected) Choices(Trigger trigger, int column)
    {
        if (column == When) return (Metrics.Select(m => m.Name).ToArray(), Array.FindIndex(Metrics, m => m.Metric == trigger.Metric));
        if (column == Is) return (Sides, trigger.Above ? 1 : 0);
        var items = AlertSound.Names.Prepend(ChooseFile).Append(AlertSound.Voice).ToArray();
        // A sound that is no longer offered isn't in the list, so then nothing in it is marked.
        return (items, AlertSound.IsBuiltIn(trigger.Sound) ? Array.IndexOf(items, trigger.Sound) : 0);
    }

    /// <returns>Whether anything changed.</returns>
    public static bool Choose(Trigger trigger, int column, int choice, Form? owner)
    {
        if (column == When)
        {
            var picked = Metrics[choice];
            if (picked.Metric == trigger.Metric) return false;
            // The old number means nothing for another metric, so start from a sensible one.
            (trigger.Metric, trigger.Above, trigger.Value) = (picked.Metric, picked.Above, picked.Value);
        }
        else if (column == Is) trigger.Above = choice == 1;
        else
        {
            var sound = choice > 0 ? AlertSound.Names.Append(AlertSound.Voice).ElementAt(choice - 1) : PickFile(owner);
            if (sound == null) return false;
            // The old pitch and number of times were meant for the old sound.
            (trigger.Sound, trigger.Pitch, trigger.Times) = (sound, 0, AlertSound.UsualTimes(sound));
        }
        return true;
    }

    public void Choose(int row, int column, int choice)
    {
        var trigger = (Trigger)Rows[row].Tag!;
        if (!Choose(trigger, column, choice, FindForm())) return;
        if (column == Sound) PlaySound?.Invoke(trigger);
        ShowRow(Rows[row]);
        Changed?.Invoke();
    }

    void OpenList(int row, int column, bool byMouse)
    {
        var cell = new Point(column, row);
        if (cell == _listCell && (DateTime.UtcNow - _listClosed).TotalMilliseconds < 200) return; // the click that closed it
        var trigger = (Trigger)Rows[row].Tag!;
        var (items, selected) = Choices(trigger, column);
        DropList.Open(this, FieldIn(GetCellDisplayRectangle(column, row, true)), items, selected, i =>
        {
            if (RowOf(trigger) is { } still) Choose(still.Index, column, i);
        }).Closed += (_, _) =>
        {
            (_listCell, _listClosed) = (cell, DateTime.UtcNow);
            if (byMouse) BeginInvoke(() =>
            {
                if (CurrentCellAddress != cell) return; // another box was clicked meanwhile
                Deselect();
                Theme.LetGo(this);
            });
        };
    }

    static string? PickFile(Form? owner)
    {
        using var dialog = new OpenFileDialog { Filter = "Sounds|" + string.Join(";", Settings.SoundTypes.Select(t => "*" + t)) };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        try { return Settings.KeepSound(dialog.FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, "Couldn't copy that sound: " + e.Message, "SweatKVK");
            return null;
        }
    }

    // ---- Typing and clicking

    /// <summary>Keeps what was typed and leaves the box.</summary>
    public void Deselect()
    {
        EndEdit();
        CurrentCell = null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (HitTest(e.X, e.Y).Type != DataGridViewHitTestType.Cell) Deselect(); // the empty part, or a heading
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Deselect();
    }

    // Keys pressed while typing in a box.
    protected override bool ProcessDialogKey(Keys key)
    {
        if (!IsCurrentCellInEditMode || key is not (Keys.Enter or Keys.Escape)) return base.ProcessDialogKey(key);
        if (key == Keys.Escape) CancelEdit();
        Deselect();
        return true;
    }

    protected override void OnCurrentCellDirtyStateChanged(EventArgs e)
    {
        base.OnCurrentCellDirtyStateChanged(e);
        if (IsCurrentCellDirty && CurrentCell is DataGridViewCheckBoxCell) CommitEdit(DataGridViewDataErrorContexts.Commit); // counts at once
    }

    protected override void OnCellValueChanged(DataGridViewCellEventArgs e)
    {
        base.OnCellValueChanged(e);
        if (_showing || e.RowIndex < 0 || Rows[e.RowIndex].Tag is not Trigger trigger) return;
        var text = Rows[e.RowIndex].Cells[e.ColumnIndex].Value?.ToString()?.Trim() ?? "";
        if (e.ColumnIndex == On) trigger.Enabled = text == "True";
        else Type(trigger, e.ColumnIndex, text);
        // Once the grid is done with this edit, show what was understood.
        BeginInvoke(() =>
        {
            if (RowOf(trigger) is { } row) { ShowRow(row); InvalidateRow(row.Index); }
            Changed?.Invoke();
        });
    }

    /// <summary>Takes over what was typed in a box, or keeps the old number if it makes no sense.</summary>
    public static void Type(Trigger trigger, int column, string text)
    {
        text = text.Trim();
        if (column == Value) trigger.Value = ParseNumber(text, trigger.Metric is Metric.Spm or Metric.Misses) ?? trigger.Value;
        else if (column == After) trigger.After = ParseSeconds(text) ?? trigger.After;
        else if (column == Before) trigger.Before = text == "" ? null : ParseSeconds(text) ?? trigger.Before;
    }

    protected override void OnCellMouseClick(DataGridViewCellMouseEventArgs e)
    {
        base.OnCellMouseClick(e);
        if (e.RowIndex >= 0 && e.Button == MouseButtons.Left) Activate(e.RowIndex, e.ColumnIndex, true);
    }

    void Activate(int row, int column, bool byMouse = false)
    {
        if (IsList(column)) OpenList(row, column, byMouse);
        else if (column == Play) PlaySound?.Invoke((Trigger)Rows[row].Tag!);
        else if (column == More)
        {
            var trigger = (Trigger)Rows[row].Tag!;
            BeginInvoke(() => { Deselect(); ShowMore?.Invoke(trigger); });
        }
        else if (column == Delete) BeginInvoke(() => Remove(row));
    }

    public void Remove(int row)
    {
        if (row >= RowCount) return;
        _triggers.Remove((Trigger)Rows[row].Tag!);
        Rows.RemoveAt(row);
        CurrentCell = null;
        Invalidate();
        Changed?.Invoke();
    }

    protected override bool ProcessDataGridViewKey(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter or Keys.F4 && CurrentCell is { } cell && (IsList(cell.ColumnIndex) || cell.ColumnIndex >= Play))
        {
            Activate(cell.RowIndex, cell.ColumnIndex);
            return true;
        }
        return base.ProcessDataGridViewKey(e);
    }

    protected override void OnEditingControlShowing(DataGridViewEditingControlShowingEventArgs e)
    {
        base.OnEditingControlShowing(e);
        e.CellStyle.BackColor = EditingPanel.BackColor = Theme.FieldHot;
        (e.Control.BackColor, e.Control.ForeColor) = (Theme.FieldHot, Theme.Text);
        if (e.Control is TextBox box) box.PlaceholderText = CurrentCell?.ColumnIndex == Before ? WholeRun : "";
    }

    protected override void OnCellMouseMove(DataGridViewCellMouseEventArgs e)
    {
        base.OnCellMouseMove(e);
        SetHot(new Point(e.ColumnIndex, e.RowIndex));
        Cursor = e.RowIndex < 0 ? Cursors.Default : e.ColumnIndex is Value or After or Before ? Cursors.IBeam : e.ColumnIndex == Gap ? Cursors.Default : Cursors.Hand;
    }

    // Moving from a cell to the empty part below the rows stays within the table, without any event for cells.
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (HitTest(e.X, e.Y).Type is DataGridViewHitTestType.Cell or DataGridViewHitTestType.ColumnHeader) return;
        SetHot(new Point(-1, -1));
        Cursor = Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHot(new Point(-1, -1));
        Cursor = Cursors.Default;
    }

    void SetHot(Point cell)
    {
        if (cell == _hot) return;
        var before = _hot;
        _hot = cell;
        foreach (var c in new[] { before, cell })
            if (c.X >= 0 && c.Y >= 0 && c.Y < RowCount) InvalidateCell(c.X, c.Y);
    }

    // ---- Drawing

    Rectangle FieldIn(Rectangle cell) =>
        Rectangle.FromLTRB(cell.Left + LogicalToDeviceUnits(3), cell.Top + LogicalToDeviceUnits(4), cell.Right - LogicalToDeviceUnits(3), cell.Bottom - LogicalToDeviceUnits(4));

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (e.RowIndex < 0 || e.Graphics is not { } g || Rows[e.RowIndex].Tag is not Trigger trigger) return;
        using (var back = new SolidBrush(e.CellStyle!.BackColor)) g.FillRectangle(back, e.CellBounds);
        bool hot = _hot == new Point(e.ColumnIndex, e.RowIndex)
            || (Focused && CurrentCellAddress == new Point(e.ColumnIndex, e.RowIndex)) || (IsCurrentCellInEditMode && CurrentCellAddress == new Point(e.ColumnIndex, e.RowIndex));
        var field = FieldIn(e.CellBounds);
        if (e.ColumnIndex == On)
        {
            int size = LogicalToDeviceUnits(18);
            Draw.Check(g, new Rectangle(e.CellBounds.X + (e.CellBounds.Width - size) / 2, e.CellBounds.Y + (e.CellBounds.Height - size) / 2, size, size), trigger.Enabled, hot);
        }
        else if (e.ColumnIndex < Play)
        {
            var (text, placeholder) = Shown(e.RowIndex, e.ColumnIndex);
            Draw.Field(g, field, text, e.CellStyle.Font ?? Font, this, IsList(e.ColumnIndex), hot, trigger.Enabled && !placeholder,
                wrong: e.ColumnIndex == Before && trigger.NeverPlays);
        }
        else if (e.ColumnIndex != Gap)
        {
            if (hot) Draw.Fill(g, field, LogicalToDeviceUnits(4), Theme.FieldHot);
            TextRenderer.DrawText(g, e.ColumnIndex == Play ? "\u25B6" : e.ColumnIndex == More ? "\uE713" : "\u2715", e.ColumnIndex == More ? _icons : e.CellStyle.Font, field,
                !hot ? Theme.Muted : e.ColumnIndex == Play ? Theme.Accent : e.ColumnIndex == More ? Theme.Text : Theme.Red,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        e.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _icons.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (RowCount > 0) return;
        TextRenderer.DrawText(e.Graphics, "No triggers yet, so nothing will play. Add one below.", Font, ClientRectangle, Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    /// <summary>Takes 1.5 and 1,5, with or without a unit after it.</summary>
    /// <param name="thousands">Read 1,315 as 1315, for numbers that large.</param>
    public static double? ParseNumber(string text, bool thousands = false)
    {
        text = text.Trim().TrimEnd('%', 's', 'S', ' ');
        text = thousands && Regex.IsMatch(text, @"^[1-9]\d{0,2}([,.]\d{3})+$") ? Regex.Replace(text, "[,.]", "") : text.Replace(',', '.');
        return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n <= 10_000_000 ? n : null;
    }
    static int? ParseSeconds(string text) => ParseNumber(text) is { } n and <= 36000 ? (int)Math.Round(n) : null;
}