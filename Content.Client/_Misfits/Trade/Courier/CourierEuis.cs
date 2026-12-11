// #Cythisiax Added - client side of the /courier panel and the yes or no courier prompts
using System.Numerics;
using Content.Client.Eui;
using Content.Shared._Misfits.Trade.Courier;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Misfits.Trade.Courier;

public sealed class CourierPanelEui : BaseEui
{
    private readonly DefaultWindow _window;
    private readonly BoxContainer _body;
    private bool _showRecipients;

    public CourierPanelEui()
    {
        _window = new DefaultWindow
        {
            Title = Loc.GetString("courier-panel-title"),
            MinSize = new Vector2(460, 420),
            SetSize = new Vector2(520, 520),
        };
        _body = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, Margin = new Thickness(6) };
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, HorizontalExpand = true };
        scroll.AddChild(_body);
        _window.Contents.AddChild(scroll);
        _window.OnClose += () => SendMessage(new CloseEuiMessage());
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
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not CourierPanelState cast)
            return;
        if (cast.HeldParcelItem == null)
            _showRecipients = false;
        Build(cast);
    }

    private static Label Heading(string text) => new() { Text = text, StyleClasses = { "LabelHeading" } };
    private static Label Sub(string text) => new() { Text = text, StyleClasses = { "LabelSubText" } };

    private void Build(CourierPanelState s)
    {
        _body.RemoveAllChildren();

        var top = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
        top.AddChild(new Label { Text = Loc.GetString("courier-panel-status", ("caps", s.Caps), ("couriers", s.CouriersOnline)), HorizontalExpand = true });
        var refresh = new Button { Text = Loc.GetString("courier-panel-refresh") };
        refresh.OnPressed += _ => SendMessage(new CourierRefreshMessage());
        top.AddChild(refresh);
        _body.AddChild(top);

        // couriers see the job board first
        if (s.IsCourier)
        {
            _body.AddChild(Heading(Loc.GetString("courier-panel-jobs")));
            var any = false;
            foreach (var m in s.Missions)
            {
                if (m.CanCancel)
                    continue;
                any = true;
                AddMissionRow(m);
            }
            if (!any)
                _body.AddChild(Sub(Loc.GetString("courier-panel-no-jobs")));
        }

        _body.AddChild(Heading(Loc.GetString("courier-panel-send", ("fee", s.Fee))));
        if (s.HeldParcelItem != null)
        {
            _body.AddChild(new Label { Text = Loc.GetString("courier-panel-holding-parcel", ("item", s.HeldParcelItem)) });
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
            var cancel = new Button { Text = Loc.GetString("courier-panel-cancel-wrap") };
            cancel.OnPressed += _ => SendMessage(new CourierUnwrapMessage());
            row.AddChild(cancel);
            var request = new Button { Text = Loc.GetString("courier-panel-request") };
            request.OnPressed += _ =>
            {
                _showRecipients = !_showRecipients;
                Build(s);
            };
            row.AddChild(request);
            _body.AddChild(row);

            if (_showRecipients)
            {
                _body.AddChild(Sub(Loc.GetString("courier-panel-pick-recipient", ("fee", s.Fee))));
                if (s.Recipients.Count == 0)
                    _body.AddChild(Sub(Loc.GetString("courier-panel-no-recipients")));
                foreach (var r in s.Recipients)
                {
                    var rRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
                    rRow.AddChild(new Label { Text = $"{r.Name} ({r.Region})", HorizontalExpand = true, VerticalAlignment = Control.VAlignment.Center });
                    var send = new Button { Text = Loc.GetString("courier-panel-send-button") };
                    var target = r.Entity;
                    send.OnPressed += _ =>
                    {
                        _showRecipients = false;
                        SendMessage(new CourierRequestMessage(target));
                    };
                    rRow.AddChild(send);
                    _body.AddChild(rRow);
                }
            }
        }
        else if (s.WrappableItem != null)
        {
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
            row.AddChild(new Label { Text = Loc.GetString("courier-panel-in-hand", ("item", s.WrappableItem)), HorizontalExpand = true, VerticalAlignment = Control.VAlignment.Center });
            var wrap = new Button { Text = Loc.GetString("courier-panel-wrap") };
            wrap.OnPressed += _ => SendMessage(new CourierWrapMessage());
            row.AddChild(wrap);
            _body.AddChild(row);
        }
        else
        {
            _body.AddChild(Sub(Loc.GetString("courier-panel-hold-something")));
        }

        var sent = false;
        foreach (var m in s.Missions)
        {
            if (!m.CanCancel && s.IsCourier)
                continue;
            if (!sent)
            {
                _body.AddChild(Heading(Loc.GetString("courier-panel-your-parcels")));
                sent = true;
            }
            AddMissionRow(m);
        }
    }

    private void AddMissionRow(CourierMissionEntry m)
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8, Margin = new Thickness(0, 1) };
        row.AddChild(new RichTextLabel { HorizontalExpand = true, Text = m.Text });
        if (m.CanAccept)
        {
            var accept = new Button { Text = Loc.GetString("courier-offer-accept") };
            var id = m.Id;
            accept.OnPressed += _ => SendMessage(new CourierAcceptMessage(id));
            row.AddChild(accept);
        }
        if (m.CanCancel)
        {
            var cancel = new Button { Text = Loc.GetString("courier-panel-cancel-request") };
            var id = m.Id;
            cancel.OnPressed += _ => SendMessage(new CourierCancelMessage(id));
            row.AddChild(cancel);
        }
        _body.AddChild(row);
    }
}

public sealed class CourierPromptEui : BaseEui
{
    private readonly DefaultWindow _window;
    private readonly RichTextLabel _text;
    private readonly Button _yes;
    private readonly Button _no;

    public CourierPromptEui()
    {
        _window = new DefaultWindow { MinSize = new Vector2(360, 150) };
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 10, Margin = new Thickness(8) };
        _text = new RichTextLabel { HorizontalExpand = true };
        box.AddChild(_text);
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8, HorizontalAlignment = Control.HAlignment.Right };
        _yes = new Button();
        _no = new Button();
        _yes.OnPressed += _ => SendMessage(new CourierPromptAnswerMessage(true));
        _no.OnPressed += _ => SendMessage(new CourierPromptAnswerMessage(false));
        row.AddChild(_yes);
        row.AddChild(_no);
        box.AddChild(row);
        _window.Contents.AddChild(box);
        _window.OnClose += () => SendMessage(new CloseEuiMessage());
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
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not CourierPromptState cast)
            return;
        _window.Title = cast.Title;
        _text.Text = cast.Text;
        _yes.Text = cast.YesText;
        _no.Text = cast.NoText;
    }
}
