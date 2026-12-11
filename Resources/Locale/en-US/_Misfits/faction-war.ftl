# Faction War Panel (FactionWarWindow GUI) - #Misfits Add
# #Misfits Refactor - /war panel redesign: tabs, war cards with inline join/ceasefire, guided declare form.

faction-war-cmd-desc = Opens the Raid panel.
faction-war-join-cmd-desc = Opens the Raid panel on the Raids tab, where you can join a side.

# #Cythisiax Changed - /raid opens this window, so it talks about raids now instead of wars
faction-war-window-title = Raid
faction-war-refresh = Refresh
# #Cythisiax Changed - one short line on what a faction raid needs
faction-war-raid-notice = To raid a faction, own an area touching their base and keep 3 of your people inside it. Their base turns grey on the map when you can.

# Summary row
faction-war-summary-no-character = No character
faction-war-summary-not-in-war = You are not in any raid. { $count ->
    [0] No raids this round.
    [one] 1 raid this round.
   *[other] { $count } raids this round.
}
faction-war-summary-in-war = You fight for { $side } in { $war }.

# Tabs
faction-war-tab-wars = Raids
faction-war-tab-wars-count = Raids ({ $count })
faction-war-tab-declare = Start a Raid
faction-war-tab-mine = My requests
faction-war-tab-mine-count = My requests ({ $count } open)

# Wars tab
faction-war-no-active-wars = No raids this round.
faction-war-no-my-wars = You haven't started or joined a raid this round.
faction-war-role-declarer = You started this raid
faction-war-role-target = This raid is against you
faction-war-role-joined = You joined { $side }
faction-war-card-declared = Started by { $by } against { $against }
faction-war-phase-pending = Gathering sides
faction-war-phase-review = Reviewing sides
faction-war-phase-active = Active
faction-war-side-count = { $count ->
    [one] 1 fighter
   *[other] { $count } fighters
}
faction-war-side-count-you = { $count ->
    [one] 1 fighter, including you
   *[other] { $count } fighters, including you
}
faction-war-join-side-button = Join { $side }
faction-war-join-confirm-button = Confirm: become KOS
faction-war-join-kos-confirm = Joining makes you Kill-On-Sight to the other side until the raid ends. Press again to confirm.
# #Cythisiax Edited - shortened footer so it reads at a glance
faction-war-join-kos-note = You can join a side while a raid is gathering sides. Once you join, you are Kill-On-Sight to the other side until the raid ends.
faction-war-ceasefire-hint = You started this fight, so you can offer to end it.
faction-war-ceasefire-button = Propose ceasefire
faction-war-ceasefire-confirm = Confirm ceasefire offer

# Incoming ceasefire banner
faction-war-ceasefire-incoming = { $name } proposes a ceasefire.
faction-war-ceasefire-incoming-hint = Accepting ends the war for both sides.
faction-war-ceasefire-accept = Accept ceasefire
faction-war-ceasefire-reject = Reject

# Declare tab
faction-war-step-target = 1. Who do you want to raid?
faction-war-kind-faction = Faction
faction-war-kind-group = Group
faction-war-select-faction = Select a faction...
faction-war-select-group = Select a group...
faction-war-step-reason = 2. Why?
faction-war-casus-belli-placeholder = Give your reason for the raid...
faction-war-reason-counter = { $count } / { $min } words minimum
faction-war-step-review = 3. Review
faction-war-preview-locked = You can't start a raid right now. See the message above.
faction-war-preview-no-targets = There is nobody you can raid right now.
faction-war-preview-pick-target = Pick a faction or group to raid.
# #Cythisiax Added - shown when the picked faction isn't ready to be raided yet
faction-war-preview-blocked = You can't raid [bold]{ $target }[/bold] yet. { $reason }
faction-war-preview-need-reason = You will raid [bold]{ $target }[/bold]. Give a reason of at least { $min } words.
faction-war-preview-ready = You will raid [bold]{ $target }[/bold], because: [italic]"{ $reason }"[/italic]
# #Cythisiax Added - tags in the target list
faction-war-target-ready = { $name }
faction-war-target-not-ready = { $name } (not ready)
# #Cythisiax Added - someone with no faction tried to raid a faction
faction-war-raid-need-faction = You need to be in a faction to raid a faction. You can still raid groups.
# #Cythisiax Changed - war prep is 1 minute now
faction-war-rules = What happens next: 1 minute for people to join a side from the Raids tab. Then each side's leader checks who joined, and the raid goes live.
faction-war-declare-button = Start raid
faction-war-declare-confirm = Press again to start
faction-war-confirm-prompt = Press Start again to raid { $target }.

# War invitation popup
faction-war-invite-title = Raid invitation
faction-war-invite-header = Join { $side }?
faction-war-invite-body = [bold]{ $inviter }[/bold] has invited you to fight for [bold]{ $side }[/bold].
faction-war-invite-note = Accepting makes you Kill-On-Sight to the other side until the raid ends.
faction-war-invite-accept = Join side
faction-war-invite-decline = Decline

# Side review popup
faction-war-review-title = Review your side
faction-war-review-header = Who fights for { $side }?
faction-war-review-hint = Everyone stays on your side unless you mark them for removal.
faction-war-review-empty = Nobody else joined your side.
faction-war-review-remove = Remove
faction-war-review-count = Keeping { $keep }, removing { $remove }.
faction-war-review-submit = Confirm side
