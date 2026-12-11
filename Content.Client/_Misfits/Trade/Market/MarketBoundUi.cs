// #Cythisiax Add - Market terminal client BUI
using Content.Shared._Misfits.Trade.Market;
using Robust.Client.UserInterface;

namespace Content.Client._Misfits.Trade.Market;

public sealed class MarketBoundUi(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private MarketWindow? _window;

    protected override void Open()
    {
        base.Open();

        _window = new MarketWindow();
        _window.OnClose += Close;
        _window.OnListRequest += msg => SendMessage(msg);
        _window.OnViewRequest += id => SendMessage(new SelectOrderBookMessage(id));
        _window.OnPurchase += (id, quantity) => SendMessage(new PurchaseListingMessage(id, quantity));
        _window.OnCancel += orderId => SendMessage(new CancelOrderMessage(orderId));

        _window.OpenCentered();
    }

    // #Cythisiax Changed - market data now comes in as a per player message instead of shared UI state
    private void ApplyState(MarketStateMessage marketState)
    {
        // #Cythisiax Add - Keep the title in sync with the server state.
        _window?.SetMarketName(marketState.MarketName, marketState.TerminalLocation);
        _window?.UpdateItemSummaries(marketState.ItemSummaries);
        _window?.UpdateOrderBook(marketState.SelectedOrderBook, marketState.TerminalLocation);
        _window?.UpdateMyOrders(marketState.MyOrders, marketState.MyCompletedOrders);
        _window?.UpdateDeliveries(marketState.Deliveries);
        _window?.UpdateFeed(marketState.Feed);
        _window?.UpdateDepositedItems(marketState.DepositedItems,
            slotKey => SendMessage(new MarketWithdrawItemMessage(slotKey)));
        _window?.UpdateBalances(marketState.Bottlecaps);
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);

        switch (message)
        {
            case MarketStateMessage state:
                ApplyState(state);
                break;
            case MarketActionResult result:
                _window?.ShowActionResult(result.Message, result.Success);
                break;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (_window != null)
            _window.OnClose -= Close;
        _window?.Close();
        _window?.Dispose();
    }
}
