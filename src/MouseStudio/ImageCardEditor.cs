using System.Windows;
using System.Windows.Controls;

namespace MouseLab5;

public partial class StudioWindow
{
    readonly HashSet<MacroStep> foldedImageCards = [];

    void RenderImageSteps(List<ListBoxItem> items)
    {
        foldedImageCards.RemoveWhere(step => !steps.Contains(step));
        int number = 0;
        for (int index = 0; index < steps.Count;)
        {
            var step = steps[index];
            if (TaskOf(step) != imageTask) { index++; continue; }
            if (!MacroJob.IsImage(step))
            {
                items.Add(AddEditorRow(step, SimpleImageAction(step, numbered: ++number)));
                index++;
                continue;
            }

            int end = ImageCardEnd(index);
            var header = new DockPanel { LastChildFill = true };
            bool folded = foldedImageCards.Contains(step);
            var fold = CardButton(folded ? "▸" : "▾", () =>
            {
                if (!Commit()) return;
                if (!foldedImageCards.Add(step)) foldedImageCards.Remove(step);
                RefreshSteps(steps.IndexOf(step));
            });
            System.Windows.Automation.AutomationProperties.SetName(fold, folded ? "이미지 행동 펼치기" : "이미지 행동 접기");
            header.Children.Add(fold);
            header.Children.Add(new TextBlock { Text = $"{++number:00}", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2,0,7,0) });
            if (DecodePreview(step.Template) is { } bitmap)
                header.Children.Add(new Image { Source = bitmap, Width = 58, Height = 36, Margin = new Thickness(0, 0, 8, 0) });
            header.Children.Add(new TextBlock { Text = Describe(step), FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var face = new StackPanel();
            face.Children.Add(header);
            var commands = new WrapPanel { Margin = new Thickness(3, 4, 0, 0) };
            var wait = new TextBlock { Text = step.WaitWithoutLimit ? "계속 기다림" : $"최대 {Seconds(step.Value)}초 기다림",
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,10,4) };
            commands.Children.Add(wait);
            if (step is { Action: "이미지 기다리기", DesktopSearch: true })
            {
                commands.Children.Add(CardButton(step.RepeatWhileVisible ? "✓ 보이는 동안 반복" : "보이는 동안 반복", () =>
                {
                    if (!Commit()) return;
                    RememberSteps();
                    step.RepeatWhileVisible = !step.RepeatWhileVisible;
                    RefreshSteps(steps.IndexOf(step));
                }));
            }
            face.Children.Add(commands);
            face.Margin = new Thickness(2);
            items.Add(AddEditorRow(step, face));
            if (!folded)
            {
                for (int i = index + 1; i < end; i++)
                {
                    var action = AddEditorRow(steps[i], SimpleImageAction(steps[i]));
                    action.Margin = new Thickness(24, 0, 0, 3);
                    items.Add(action);
                }
                if (step.Action == "이미지 기다리기") RenderImageActionPicker(step);
            }
            index = end;
        }
    }

    FrameworkElement SimpleImageAction(MacroStep step, int? numbered = null)
    {
        string label = step.Action == "찾은 위치 클릭" ? "찾은 이미지 클릭" : step.Action;
        string detail = Describe(step);
        return new TextBlock { Text = (numbered.HasValue ? $"{numbered:00}  " : "↳  ") + label + "  ·  " + detail,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = detail, Margin = new Thickness(2, 3, 2, 3) };
    }

    Button CardButton(string label, Action run, bool primary = false)
    {
        var button = MakeButton(label, run, primary);
        button.MinHeight = 32;
        button.Padding = new Thickness(10, 4, 10, 4);
        button.Margin = new Thickness(0, 0, 5, 4);
        return button;
    }

    void RenderImageActionPicker(MacroStep card)
    {
        var footer = new StackPanel();
        ListBoxItem? row = null;
        var toggle = CardButton("＋ 행동 추가", () =>
        {
            if (!Commit() || configuringStep || workspaceDialog || recording) return;
            actionPickerCard = actionPickerCard == card ? null : card;
            RefreshSteps(steps.IndexOf(card));
            if (actionPickerCard == card &&
                StepList.Items.OfType<ListBoxItem>().FirstOrDefault(item => Equals(item.Tag, row?.Tag)) is { } replacement)
                StepList.ScrollIntoView(replacement);
        });
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        footer.Children.Add(toggle);
        if (actionPickerCard == card)
        {
            var buttons = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            buttons.Children.Add(CardButton("찾은 이미지 클릭", () =>
            {
                if (!Commit()) return;
                var step = Clone(card);
                step.Action = "찾은 위치 클릭";
                step.Template = "";
                step.DesktopSearch = false;
                step.UseFoundTarget = card.DesktopSearch;
                step.RepeatWhileVisible = false;
                step.DelayAfter = 0;
                AppendEditorActions([step], card);
            }, true));
            buttons.Children.Add(CardButton("녹화", () => ToggleRecording(card)));
            buttons.Children.Add(CardButton("화면 위치 클릭", () => AddPositionAction("클릭", 0, card)));
            buttons.Children.Add(CardButton("마우스 이동", () => AddPositionAction("이동", 300, card)));
            buttons.Children.Add(CardButton("끌어 놓기", () => AddPositionAction("드래그", 500, card)));
            buttons.Children.Add(CardButton("휠 굴리기", () => AddImageWheel(card)));
            buttons.Children.Add(CardButton("키·단축키 누르기", () =>
                ShowInputPicker(workspaceNumber, card.DesktopSearch, input => AppendEditorActions([input], card))));
            buttons.Children.Add(CardButton("글자 입력", () => AddTextOrDelay(card, text: true)));
            buttons.Children.Add(CardButton("잠시 기다리기", () => AddTextOrDelay(card, text: false)));
            var box = new StackPanel();
            box.Children.Add(Heading("이 이미지가 보이면 실행", 14));
            box.Children.Add(buttons);
            footer.Children.Add(new Border { Child = box, Background = Hex("#EDF3FF"),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 2, 0, 5) });
        }
        var key = (Card: card, Footer: true);
        row = new ListBoxItem { Tag = key, Content = footer, Focusable = false, Margin = new Thickness(24, 0, 0, 11),
            Template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) } };
        StepList.Items.Add(row);
    }

    void AddImageWheel(MacroStep card)
    {
        if (!Commit()) return;
        var panel = new StackPanel();
        var direction = Choices(0, "아래로", "위로");
        var count = new TextBox { Text = "1" };
        Field(panel, "방향", direction);
        Field(panel, "칸 수", count);
        Form("휠 굴리기", panel, () =>
        {
            if (!int.TryParse(count.Text, out int notches) || notches is < 1 or > 100) return false;
            var step = new MacroStep { Action = "스크롤", Value = notches * (direction.SelectedIndex == 0 ? -120 : 120),
                DelayAfter = 0, UseFoundTarget = card.DesktopSearch };
            if (!card.DesktopSearch)
                step.UseMousePosition = true;
            AppendEditorActions([step], card);
            return true;
        }, applyLabel: "동작 추가").ShowDialog();
    }

    void MoveImageRow(int delta)
    {
        var selectedStep = editingStep!;
        int index = steps.IndexOf(selectedStep);
        int start = index, end = index + 1;
        int other;
        if (MacroJob.IsImage(selectedStep))
        {
            end = ImageCardEnd(index);
            if (delta < 0)
                other = ImageParent(selectedStep) is { } parent ? steps.IndexOf(parent) : -1;
            else other = end < steps.Count && TaskOf(steps[end]) == imageTask ? ImageCardEnd(end) : -1;
        }
        else
        {
            other = index + delta;
            if (other < 0 || other >= steps.Count || MacroJob.IsImage(steps[other]) || TaskOf(steps[other]) != imageTask) return;
            if (delta > 0) other++;
        }
        if (other < 0 || other == end) return;
        int first = Math.Min(start, other), last = Math.Max(end, other);
        if (steps.GetRange(first, last-first).Any(step => step.RepeatGroupId != selectedStep.RepeatGroupId))
        {
            Notify("반복 묶음의 경계를 넘겨 옮기려면 먼저 묶음을 해제하세요", true);
            return;
        }
        RememberSteps();
        var block = steps.GetRange(start, end - start);
        steps.RemoveRange(start, end - start);
        int insert = other > start ? other - block.Count : other;
        steps.InsertRange(insert, block);
        RefreshSteps(insert);
    }
}
