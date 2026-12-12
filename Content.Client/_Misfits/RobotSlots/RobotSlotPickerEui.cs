// #Cythisiax Added - client side of the robot picker popup, only uses stock engine UI so it stays inside the client sandbox
using System.Numerics;
using Content.Client.Eui;
using Content.Shared._Misfits.RobotSlots;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Misfits.RobotSlots;

public sealed class RobotSlotPickerEui : BaseEui
{
    private readonly DefaultWindow _window;
    private readonly GridContainer _grid;

    public RobotSlotPickerEui()
    {
        _grid = new GridContainer
        {
            Columns = 4,
            HorizontalExpand = true,
        };

        var hint = new Label
        {
            Text = Loc.GetString("robot-slot-picker-hint"),
            HorizontalAlignment = Control.HAlignment.Center,
            Margin = new Thickness(0, 0, 0, 6),
        };

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(6),
        };
        box.AddChild(hint);
        box.AddChild(new ScrollContainer
        {
            HScrollEnabled = false,
            VerticalExpand = true,
            MinSize = new Vector2(0, 320),
            Children = { _grid },
        });

        _window = new DefaultWindow
        {
            Title = Loc.GetString("robot-slot-picker-title"),
            MinSize = new Vector2(560, 420),
        };
        _window.Contents.AddChild(box);
        _window.OnClose += () => SendMessage(new CloseEuiMessage());
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not RobotSlotPickerEuiState cast)
            return;

        _window.Title = cast.Title;
        _grid.RemoveAllChildren();

        foreach (var entry in cast.Entries)
            _grid.AddChild(BuildTile(entry));
    }

    private Control BuildTile(RobotSlotPickerEntry entry)
    {
        var icon = new EntityPrototypeView
        {
            Scale = new Vector2(2, 2),
            MinSize = new Vector2(64, 64),
            HorizontalAlignment = Control.HAlignment.Center,
        };
        if (entry.PreviewPrototype != null)
            icon.SetPrototype(entry.PreviewPrototype);

        var label = new Label
        {
            Text = entry.Current ? Loc.GetString("robot-slot-picker-current", ("name", entry.Label)) : entry.Label,
            HorizontalAlignment = Control.HAlignment.Center,
            ClipText = true,
        };

        var inner = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
        };
        inner.AddChild(icon);
        inner.AddChild(label);

        var button = new Button
        {
            MinSize = new Vector2(128, 100),
            Margin = new Thickness(2),
            ToolTip = entry.Label,
        };
        button.AddChild(inner);

        var index = entry.Index;
        button.OnPressed += _ => SendMessage(new RobotSlotPickMessage(index));
        return button;
    }

    public override void Opened()
    {
        base.Opened();
        _window.OpenCentered();
    }

    public override void Closed()
    {
        base.Closed();
        _window.Close();
        _window.Dispose();
    }
}
