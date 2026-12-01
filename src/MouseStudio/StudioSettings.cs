using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MouseLab5;

public partial class StudioWindow
{
    static IEnumerable<(int Id,string Label,string Default)> HotkeyRows()
    {
        for(int id=1;id<=5;id++) yield return (100+id,$"{id}번 직접 사용",$"Ctrl+D{id}");
        for(int id=1;id<=5;id++) yield return (300+id,$"{id}번 실행·중지",$"Ctrl+Alt+D{id}");
        yield return (400,"긴급 중단","F8");
        yield return (403,"녹화 시작·종료","F9");
    }

    static bool ParseHotkey(string text,out uint modifiers,out uint code)
    {
        modifiers=Native.NOREPEAT;code=0;
        var parts=text.Split('+',StringSplitOptions.TrimEntries);
        foreach(var part in parts.SkipLast(1))
        {
            uint flag=part.ToUpperInvariant() switch
            {
                "CTRL" => Native.CONTROL, "ALT" => Native.ALT, "SHIFT" => Native.SHIFT, _=>0
            };
            if(flag==0||(modifiers&flag)!=0)return false;
            modifiers|=flag;
        }
        var name=parts[^1];
        if(name.Length==1&&char.IsAsciiDigit(name[0]))name="D"+name;
        if(!Enum.TryParse<Key>(name,true,out var key)||!Enum.IsDefined(key)||
           key is Key.None or Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift)return false;
        code=(uint)KeyInterop.VirtualKeyFromKey(key);
        return code!=0&&((modifiers&~Native.NOREPEAT)!=0||key is >= Key.F1 and <= Key.F24);
    }

    List<string> RegisterHotkeys(Dictionary<int,string> settings)
    {
        var failed=new List<string>();
        foreach(var row in HotkeyRows())Native.UnregisterHotKey(hwnd,row.Id);
        foreach(var row in HotkeyRows())
        {
            var combination=settings.GetValueOrDefault(row.Id,row.Default);
            if(!ParseHotkey(combination,out var mods,out var key)||!Native.RegisterHotKey(hwnd,row.Id,mods,key))
                failed.Add($"{row.Label} ({combination})");
        }
        return failed;
    }

    void EditHotkeys(object sender,RoutedEventArgs e)
    {
        var panel=new StackPanel();
        var fields=HotkeyRows().ToDictionary(row=>row.Id,row=>new TextBox{Text=presetStore.Hotkeys.GetValueOrDefault(row.Id,row.Default)});
        foreach(var row in HotkeyRows())Field(panel,row.Label,fields[row.Id]);
        var errors=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Hex("#C93751"),Margin=new Thickness(0,10,0,0)};
        panel.Children.Add(errors);
        Form("단축키 설정",new ScrollViewer{Content=panel,MaxHeight=SystemParameters.WorkArea.Height-180},()=>
        {
            var candidate=fields.ToDictionary(field=>field.Key,field=>field.Value.Text.Trim());
            var old=presetStore.Hotkeys;
            var failed=RegisterHotkeys(candidate);
            if(failed.Count==0)
            {
                presetStore.Hotkeys=candidate;
                if(SavePresetStore()){hotkeyConflicts=0;Notify("단축키 저장 완료");return true;}
                presetStore.Hotkeys=old;
            }
            hotkeyConflicts=RegisterHotkeys(old).Count;
            errors.Text=failed.Count>0?"등록할 수 없는 단축키\n"+string.Join("\n",failed):"단축키를 저장하지 못했습니다";
            return false;
        }).ShowDialog();
    }

    void EditLayouts(object sender,RoutedEventArgs e)
    {
        var panel=new StackPanel();
        var layouts=Choices(-1,presetStore.Layouts.Keys.Order().ToArray());
        var name=new TextBox{MaxLength=80};
        Field(panel,"저장한 배치",layouts);
        Field(panel,"새 배치 이름",name);
        Window? dialog=null;
        panel.Children.Add(MakeButton("현재 배치 저장",()=>
        {
            var key=name.Text.Trim();
            if(key.Length==0)return;
            if(presetStore.Layouts.ContainsKey(key))
            {
                Notify("이미 사용 중인 배치 이름입니다",true);
                return;
            }
            presetStore.Layouts[key]=new PointerLayout{Assignments=[..presetStore.Assignments],
                QuickClicks=presetStore.QuickClicks.Select(job=>job==null?null:PresetStore.Copy(job)).ToArray(),Manual=selected,Mode=mode};
            if(!SavePresetStore()){presetStore.Layouts.Remove(key);return;}
            dialog!.Close();Notify("배치 저장 완료");
        }));
        dialog=Form("마우스 배치",panel,()=>
        {
            if(layouts.SelectedItem is not string key||!presetStore.Layouts.TryGetValue(key,out var layout))return false;
            if(slots.Any(slot=>slot.Running)||paused.Values.Any(value=>value))
            {
                Notify("실행 중인 작업을 중지한 뒤 불러와 주세요",true);
                return false;
            }
            if(layout.Assignments.Length!=5||layout.QuickClicks.Length!=5||layout.Manual is <1 or >5||layout.Mode is <0 or >2)return false;
            if(!ConfirmEditorChange())return false;
            var oldAssignments=presetStore.Assignments;var oldQuick=presetStore.QuickClicks;int oldMode=presetStore.PointerMode;
            presetStore.Assignments=layout.Assignments.Select(id=>presetStore.Find(id)?.Id).ToArray();
            presetStore.QuickClicks=layout.QuickClicks.Select(job=>job==null?null:PresetStore.Copy(job)).ToArray();
            presetStore.PointerMode=layout.Mode;
            if(!SavePresetStore())
            {
                presetStore.Assignments=oldAssignments;presetStore.QuickClicks=oldQuick;presetStore.PointerMode=oldMode;
                return false;
            }
            bank.Selected=layout.Manual;SelectPointer(layout.Manual,false);
            SetMode(layout.Mode,false);LoadEditorNumber(workspaceNumber);Notify("배치 적용 완료");
            return true;
        });
        dialog.ShowDialog();
    }
}
