// #Cythisiax Added - server side of the /courier panel and the yes or no courier prompts
using Content.Server.EUI;
using Content.Shared._Misfits.Trade.Courier;
using Content.Shared.Eui;

namespace Content.Server._Misfits.Trade.Courier;

/// <summary>The /courier panel. All the work happens in CourierSystem, this just passes buttons along.</summary>
public sealed class CourierPanelEui : BaseEui
{
    private readonly CourierSystem _courier;

    public CourierPanelEui(CourierSystem courier)
    {
        _courier = courier;
    }

    public override EuiStateBase GetNewState()
    {
        return _courier.BuildPanelState(Player);
    }

    public override void Opened()
    {
        base.Opened();
        _courier.RegisterPanel(this);
        StateDirty();
    }

    public override void Closed()
    {
        base.Closed();
        _courier.UnregisterPanel(this);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (Player.AttachedEntity is not { } user)
            return;

        switch (msg)
        {
            case CourierRefreshMessage:
                StateDirty();
                break;
            case CourierWrapMessage:
                _courier.TryWrapHeld(user);
                break;
            case CourierUnwrapMessage:
                _courier.TryUnwrapHeld(user);
                break;
            case CourierRequestMessage request:
                _courier.TryRequestCourier(user, request.Recipient);
                break;
            case CourierAcceptMessage accept:
                _courier.TryAccept(user, accept.MissionId);
                break;
            case CourierCancelMessage cancel:
                _courier.TryCancel(user, cancel.MissionId);
                break;
        }
    }
}

/// <summary>A yes or no question. The answer goes to the callback once, then the window closes.</summary>
public sealed class CourierPromptEui : BaseEui
{
    private readonly CourierPromptState _state;
    private readonly Action<bool> _onAnswer;
    private bool _answered;

    public CourierPromptEui(CourierPromptState state, Action<bool> onAnswer)
    {
        _state = state;
        _onAnswer = onAnswer;
    }

    public override EuiStateBase GetNewState() => _state;

    public override void Opened()
    {
        base.Opened();
        StateDirty();
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (msg is not CourierPromptAnswerMessage answer || _answered)
            return;
        _answered = true;
        _onAnswer(answer.Yes);
        Close();
    }
}
