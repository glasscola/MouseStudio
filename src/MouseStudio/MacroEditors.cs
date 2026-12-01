using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace MouseLab5;

public partial class StudioWindow
{
    sealed record EditorDraft(string? Id, string Name, List<MacroStep> Steps, List<string> Tabs,
        int Task, int Step, string Repeat, bool Infinite, string Interval, int Position,
        string Baseline, List<MacroStep>[] Undo, bool Dirty);

    readonly Dictionary<bool, EditorDraft> editorDrafts = [];
    readonly List<string> imageTaskNames = [];
    bool imageEditor;
    bool showImageSettings;
    int imageTask;
    MacroStep? actionPickerCard;
    StackPanel? favoriteKeyButtons;

    static bool IsImageEditor(MacroJob job) => job.ImageEditor || job.Steps.Any(MacroJob.IsImage);

    void LoadEditorKind(MacroJob job)
    {
        imageEditor = IsImageEditor(job);
        imageTask = 0;
        imageTaskNames.Clear();
        imageTaskNames.AddRange(job.ImageTabs);
        actionPickerCard = null;
    }

    void SwitchMacroEditor(bool image)
    {
        if (imageEditor == image || configuringStep || workspaceDialog || recording || !Commit()) return;
        StoreEditorDraft();
        RestoreEditorDraft(image);
    }

    void StoreEditorDraft()
    {
        editorDrafts[imageEditor] = new(editingPresetId, ProfileName.Text, [..steps], [..imageTaskNames],
            imageTask, steps.IndexOf(editingStep!), RepeatCount.Text, Infinite.IsChecked == true,
            RepeatInterval.Text, PositionBasis.SelectedIndex, cleanEditor, undoSteps.ToArray(), EditorSignature() != cleanEditor);
    }

    void RestoreEditorDraft(bool image)
    {
        if (!editorDrafts.Remove(image, out var draft))
        {
            ResetNewMacro(image);
            return;
        }
        LoadEditorKind(new() { ImageEditor = image, ImageTabs = draft.Tabs });
        imageTask = draft.Task;
        editingStep = null;
        editingPresetId = draft.Id;
        ProfileName.Text = draft.Name;
        steps.Clear();
        steps.AddRange(draft.Steps);
        undoSteps.Clear();
        foreach (var snapshot in draft.Undo.Reverse()) undoSteps.Push(snapshot);
        RepeatCount.Text = draft.Repeat;
        Infinite.IsChecked = draft.Infinite;
        RepeatInterval.Text = draft.Interval;
        PositionBasis.SelectedIndex = draft.Position;
        cleanEditor = draft.Baseline;
        RefreshSteps(draft.Step);
        UpdatePresetDirty();
    }

    void RefreshMacroEditorChrome()
    {
        foreach (var (button, active) in new[] { (ClickMacroButton, !imageEditor), (ImageMacroButton, imageEditor) })
        {
            button.Background = Hex(active ? "#E9F0FF" : "#FFFFFF");
            button.BorderBrush = Hex(active ? "#8BA8F5" : "#D6E0F0");
        }
        ClickPalette.Visibility = ClickTableHeader.Visibility = DirectInputButton.Visibility =
            RecordButton.Visibility = imageEditor ? Visibility.Collapsed : Visibility.Visible;
        ImageFooter.Visibility = ImageTasksScroll.Visibility = ImageSettingsToggle.Visibility =
            imageEditor ? Visibility.Visible : Visibility.Collapsed;
        UpdateImageSettings();
        EditorNumberTitle.Text = imageEditor ? "작업 순서" : "실행 순서";
        if (!imageEditor && ClickShortcuts.Children.Count == 0) BuildClickPalette();
        if (imageEditor) RefreshImageTaskTabs();
    }

    void ToggleImageSettings(object sender, RoutedEventArgs e)
    {
        if (!Commit()) return;
        showImageSettings = !showImageSettings;
        UpdateImageSettings();
    }

    void UpdateImageSettings()
    {
        EditorSettingsTabs.Visibility = !imageEditor || showImageSettings ? Visibility.Visible : Visibility.Collapsed;
        ImageSettingsToggle.Content = showImageSettings ? "설정 닫기" : "설정 보기";
    }

    void BuildClickPalette()
    {
        ClickShortcuts.Children.Add(Heading("자주 쓰는 동작", 13));
        void Add(string label, Action run)
        {
            var button = MakeButton(label, run);
            button.Margin = new Thickness(0, 5, 0, 0);
            button.MinHeight = 32;
            button.Padding = new Thickness(6, 4, 6, 4);
            ClickShortcuts.Children.Add(button);
        }
        foreach (var (label, action, value) in new (string, string, int)[]
        {
            ("왼쪽 클릭", "클릭", 0), ("오른쪽 클릭", "우클릭", 0),
            ("더블클릭", "더블 클릭", 0), ("휠 위", "스크롤", 120), ("휠 아래", "스크롤", -120),
            ("마우스 이동", "이동", 300), ("끌어 놓기", "드래그", 500)
        })
            Add(label, () => AddPositionAction(action, value));
        Add("문장 입력", () => AddTextOrDelay(null, text: true));
        Add("대기 0.5초", () => { if (Commit()) AppendEditorActions([new() { Action = "딜레이", Value = 500, DelayAfter = 0 }]); });
        var keys = Heading("내 키", 13);
        keys.Margin = new Thickness(0, 10, 0, 0);
        ClickShortcuts.Children.Add(keys);
        Add("Enter", () => AddQuickKey(new() { Keys = [13] }));
        Add("Tab", () => AddQuickKey(new() { Keys = [9] }));
        favoriteKeyButtons = new StackPanel();
        ClickShortcuts.Children.Add(favoriteKeyButtons);
        RefreshFavoriteKeys();
        Add("＋ 내 키 추가", () => ShowInputPicker(workspaceNumber, false, AddFavoriteKey));
    }

    void AddQuickKey(MacroStep key)
    {
        if (configuringStep || workspaceDialog || recording || !Commit()) return;
        var step = new MacroStep { Action = "키 입력", Keys = [..key.Keys], ExtendedKey = key.ExtendedKey,
            Value = key.Value, DelayBefore = key.DelayBefore, ActionRepeat = key.ActionRepeat, UseMousePosition = true, DelayAfter = 0 };
        AppendEditorActions([step]);
    }

    void AddFavoriteKey(MacroStep key)
    {
        if (key.Action != "키 입력") throw new InvalidOperationException("내 키에 저장할 키·단축키를 선택해 주세요.");
        if (presetStore.FavoriteKeys.Count >= 20) throw new InvalidOperationException("내 키는 최대 20개까지 저장할 수 있습니다.");
        if (presetStore.FavoriteKeys.Any(saved=>saved.Keys.SequenceEqual(key.Keys) && saved.ExtendedKey==key.ExtendedKey))
            throw new InvalidOperationException("이미 내 키에 추가한 입력입니다.");
        var favorite = new MacroStep { Action = "키 입력", Keys = [..key.Keys], ExtendedKey = key.ExtendedKey,
            Value = key.Value, ActionRepeat = key.ActionRepeat, DelayBefore = key.DelayBefore };
        presetStore.FavoriteKeys.Add(favorite);
        if (!SavePresetStore())
        {
            presetStore.FavoriteKeys.Remove(favorite);
            throw new InvalidOperationException("내 키를 저장하지 못했습니다.");
        }
        RefreshFavoriteKeys();
    }

    void RefreshFavoriteKeys()
    {
        if (favoriteKeyButtons == null) return;
        favoriteKeyButtons.Children.Clear();
        foreach (var key in presetStore.FavoriteKeys)
        {
            string label = string.Join("+", key.Keys.Select((code, index) => InputPicker.KeyName(code, index == key.Keys.Count - 1 && key.ExtendedKey)));
            var button = CardButton(label, () => AddQuickKey(key));
            button.Margin = new Thickness(0, 5, 0, 0);
            button.ToolTip = label;
            var menu = StyledMenu(button);
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            var remove = new MenuItem { Header = "내 키에서 삭제" };
            remove.Click += (_, _) =>
            {
                int index = presetStore.FavoriteKeys.IndexOf(key);
                if (index < 0) return;
                presetStore.FavoriteKeys.RemoveAt(index);
                if (!SavePresetStore()) presetStore.FavoriteKeys.Insert(index, key);
                RefreshFavoriteKeys();
            };
            menu.Items.Add(remove);
            button.ContextMenu = menu;
            favoriteKeyButtons.Children.Add(button);
        }
    }

    int TaskOf(MacroStep step) => Math.Clamp(step.ImageTab, 0, Math.Max(0, imageTaskNames.Count - 1));

    void RefreshImageTaskTabs()
    {
        if (imageTaskNames.Count == 0) imageTaskNames.Add("작업 1");
        ImageTaskTabs.Children.Clear();
        for (int i = 0; i < imageTaskNames.Count; i++)
        {
            int index = i;
            var tab = MakeButton(imageTaskNames[i], () =>
            {
                if (recording || configuringStep || workspaceDialog || !Commit() || imageTask == index) return;
                imageTask = index;
                actionPickerCard = null;
                RefreshSteps();
            });
            tab.Margin = new Thickness(0, 0, 5, 4);
            tab.MaxWidth = 150;
            if (i == imageTask) tab.Background = Hex("#E9F0FF");
            ImageTaskTabs.Children.Add(tab);
        }
        var add = MakeButton("＋", () =>
        {
            if (imageTaskNames.Count >= 12 || !Commit()) return;
            EditImageTaskName(addNew: true);
        });
        add.ToolTip = "작업 탭 추가";
        System.Windows.Automation.AutomationProperties.SetName(add, "작업 탭 추가");
        ImageTaskTabs.Children.Add(add);
        var manage = MakeButton("⋯", () => {});
        manage.Margin = new Thickness(5, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(manage, "작업 탭 관리");
        manage.Click += (_, _) =>
        {
            var menu = StyledMenu(manage);
            var rename = new MenuItem { Header = "작업 탭 이름 변경" };
            rename.Click += (_, _) => EditImageTaskName(addNew: false);
            var delete = new MenuItem { Header = "이 작업 탭 삭제", IsEnabled = imageTaskNames.Count > 1 };
            delete.Click += (_, _) => DeleteImageTask();
            menu.Items.Add(rename);
            menu.Items.Add(delete);
            menu.IsOpen = true;
        };
        ImageTaskTabs.Children.Add(manage);
    }

    void EditImageTaskName(bool addNew)
    {
        if (!Commit()) return;
        var field = new TextBox { Text = addNew ? $"작업 {imageTaskNames.Count + 1}" : imageTaskNames[imageTask], MaxLength = 24 };
        Form(addNew ? "작업 탭 추가" : "작업 탭 이름 변경", field, () =>
        {
            string name = field.Text.Trim();
            if (name.Length == 0) return false;
            if (addNew) { imageTask = imageTaskNames.Count; imageTaskNames.Add(name); }
            else imageTaskNames[imageTask] = name;
            RefreshSteps();
            if (addNew) ImageTasksScroll.ScrollToRightEnd();
            return true;
        }, applyLabel: addNew ? "추가" : "이름 변경").ShowDialog();
    }

    void DeleteImageTask()
    {
        if (imageTaskNames.Count <= 1 || AskStudio("작업 탭 삭제", $"‘{imageTaskNames[imageTask]}’의 단계도 함께 삭제할까요?") != MessageBoxResult.Yes) return;
        steps.RemoveAll(step => TaskOf(step) == imageTask);
        foreach (var step in steps.Where(step => step.ImageTab > imageTask)) step.ImageTab--;
        imageTaskNames.RemoveAt(imageTask);
        imageTask = Math.Min(imageTask, imageTaskNames.Count - 1);
        editingStep = actionPickerCard = null;
        undoSteps.Clear();
        RefreshSteps();
    }

    int ImageCardEnd(int start)
    {
        int end = start + 1;
        while (end < steps.Count && !MacroJob.IsImage(steps[end]) && TaskOf(steps[end]) == TaskOf(steps[start])) end++;
        return end;
    }

    MacroStep? ImageParent(MacroStep step)
    {
        for (int i = steps.IndexOf(step) - 1; i >= 0 && TaskOf(steps[i]) == TaskOf(step); i--)
            if (MacroJob.IsImage(steps[i])) return steps[i];
        return null;
    }

    void AppendEditorActions(IReadOnlyList<MacroStep> actions, MacroStep? card = null)
    {
        if (actions.Count == 0 || steps.Count + actions.Count > 10000)
        {
            Notify("편집할 수 있는 최대 단계 수는 10,000개입니다", true);
            return;
        }
        int cardIndex = card == null ? -1 : steps.IndexOf(card);
        if (card != null && cardIndex < 0) return;
        int index = !imageEditor ? steps.Count : cardIndex >= 0 ? ImageCardEnd(cardIndex) : steps.FindLastIndex(s => TaskOf(s) <= imageTask) + 1;
        foreach (var action in actions)
        {
            action.ImageTab = imageEditor ? imageTask : 0;
            action.ImageCardAction = card != null;
            if (card?.RepeatGroupId is { } group && index > cardIndex && steps[index - 1].RepeatGroupId == group)
            {
                action.RepeatGroupId = group;
                action.RepeatGroupCount = card.RepeatGroupCount;
            }
        }
        RememberSteps();
        steps.InsertRange(index, actions);
        actionPickerCard = null;
        RefreshSteps(index);
        RefreshWorkspaceStatus();
    }

    async void AddPositionAction(string action, int value, MacroStep? card = null)
    {
        if (configuringStep || workspaceDialog || recording || !Commit()) return;
        var step = new MacroStep { Action = action, Value = value, DelayAfter = 0 };
        if (action == "드래그")
        {
            if (!await PickDrag(step)) return;
        }
        else
        {
            if (!await ConfigureAdvanced(step)) return;
            step.PreviewImage = pickedClickPreview ?? "";
        }
        AppendEditorActions([step], card);
    }

    async Task<bool> PickDrag(MacroStep step)
    {
        configuringStep = true;
        try
        {
            Notify("드래그를 시작할 위치를 선택하세요");
            var start = await SelectDesktop("point");
            if (closed || start == null || !BindScreenPosition(step, start)) return false;
            Notify("드래그를 끝낼 위치를 선택하세요");
            var end = await SelectDesktop("point");
            if (closed || end?.Point is not [int x, int y]) return false;
            if (end.Window != start.Window)
            {
                Notify("같은 창 안에서 드래그 위치를 선택해 주세요", true);
                return false;
            }
            (step.EndX, step.EndY) = (x, y);
            return true;
        }
        finally { configuringStep = false; }
    }

    void AddTextOrDelay(MacroStep? card, bool text)
    {
        if (configuringStep || workspaceDialog || recording || !Commit()) return;
        var field = new TextBox { Text = text ? "" : "0.5", MaxLength = text ? 256 : 12 };
        var panel = new StackPanel();
        Field(panel, text ? "입력할 글자" : "기다리는 시간 (초)", field);
        Form(text ? "글자 입력" : "잠시 기다리기", panel, () =>
        {
            int ms = 0;
            if (text ? field.Text.Length == 0 : !TryDelaySeconds(field.Text, out ms)) return false;
            var step = new MacroStep { Action = text ? "문자 입력" : "딜레이", InputText = text ? field.Text : "",
                Value = ms, DelayAfter = 0, UseFoundTarget = text && card?.DesktopSearch == true,
                UseMousePosition = text && card?.DesktopSearch != true };
            AppendEditorActions([step], card);
            return true;
        }, applyLabel: "동작 추가").ShowDialog();
    }

    static bool TryDelaySeconds(string input, out int milliseconds)
    {
        milliseconds = 0;
        if (!decimal.TryParse(input, out decimal seconds) || seconds < 0 || seconds > 86400) return false;
        milliseconds = (int)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
        return true;
    }
}
