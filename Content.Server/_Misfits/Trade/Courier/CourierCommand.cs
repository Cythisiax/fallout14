// #Cythisiax Added - /courier opens the courier panel for anyone in game
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Misfits.Trade.Courier;

[AnyCommand]
public sealed class CourierCommand : IConsoleCommand
{
    public string Command => "courier";
    public string Description => "Wrap an item and hire a courier, or take courier jobs if you are one.";
    public string Help => "Usage: courier";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity == null)
        {
            shell.WriteError("You need to be in game to use this.");
            return;
        }

        IoCManager.Resolve<IEntitySystemManager>().GetEntitySystem<CourierSystem>().OpenPanel(shell.Player);
    }
}
