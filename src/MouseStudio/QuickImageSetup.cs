namespace MouseLab5;

public partial class StudioWindow
{
    internal static MacroJob CreateImageClickJob(MacroStep image, string button, bool repeat)
    {
        var click = Clone(image);
        click.Action = "찾은 위치 클릭";
        click.Template = "";
        click.Button = button;
        click.UseFoundTarget = image.DesktopSearch;
        return new MacroJob { Steps = [image, click], Repeat = repeat ? 0 : 1 };
    }
}
