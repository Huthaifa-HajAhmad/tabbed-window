using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Executes typed <see cref="EffectCommand"/> items returned by the pure Core reducer
/// against Win32 windows, Composition tab strips, PendingCoordinator, and the journal.
/// </summary>
internal sealed class AgentCommandExecutor(
    DispatcherQueueHost dispatcher,
    WindowController windows,
    RecoveryJournal journal,
    PendingCoordinator coordinator,
    Func<BackdropTier> getBackdropTier,
    Dictionary<Guid, ITabStrip> strips,
    Func<AppState> getState,
    Action<WindowEvent> dispatch)
{
    private (Guid GroupId, int OffsetX, int OffsetY, PixelRect StartBounds)? _activeStripDrag;

    public void Execute(EffectCommand command)
    {
        switch (command)
        {
            case CreateStripCommand c: CreateStrip(c); break;
            case MoveStripCommand c: MoveStrip(c); break;
            case UpdateStripTabsCommand c: UpdateStripTabs(c); break;
            case ShowStripCommand c:
                if (strips.TryGetValue(c.GroupId, out ITabStrip? s)) { s.SetZOrderAbove(c.AnchorWindow.Hwnd); s.SetVisible(true); }
                break;
            case RaiseStripCommand c:
                if (strips.TryGetValue(c.GroupId, out ITabStrip? r)) { r.SetZOrderAbove(c.AnchorWindow.Hwnd); }
                break;
            case HideStripCommand c:
                if (strips.TryGetValue(c.GroupId, out ITabStrip? h)) { h.SetVisible(false); }
                break;
            case DestroyStripCommand c:
                if (strips.Remove(c.GroupId, out ITabStrip? dead))
                {
                    dead.Dispose();
                    if (strips.Count == 0) { dispatcher.TrimGraphicsMemory(); }
                }
                break;
            case MoveWindowCommand c: windows.MoveWindowAsync(c.Target.Hwnd, c.Bounds); break;
            case StackBehindCommand c:
                if (!WindowInspector.IsWindowMinimized(c.Inactive.Hwnd)) { windows.StackBehindAsync(c.Inactive.Hwnd, c.Active.Hwnd, c.Bounds); }
                break;
            case MinimizeWindowCommand c: windows.MinimizeInactiveAsync(c.Target.Hwnd); break;
            case RestoreWindowCommand c: WindowController.ShowNoActivateAsync(c.Target.Hwnd); break;
            case RestoreInactiveCommand c: RestoreInactive(c); break;
            case ActivateWindowCommand c: ActivateTarget(c.Target); break;
            case WriteJournalCommand c: journal.Save(c.Groups); break;
        }
    }

    public void RepairAllZOrders()
    {
        foreach (TabGroup group in getState().Groups)
        {
            if (group.DisplayMode != GroupDisplayMode.FullscreenHidden && strips.TryGetValue(group.Id, out ITabStrip? strip))
            {
                strip.SetZOrderAbove(group.ActiveWindow.Hwnd);
            }
        }
    }

    private void CreateStrip(CreateStripCommand cmd)
    {
        NativeStripWindow strip = new(dispatcher, cmd.Bounds, cmd.Dpi, getBackdropTier());
        strip.TabSelected += id => dispatch(new SwitchTabRequested(cmd.GroupId, id));
        strip.TabCloseRequested += id =>
        {
            if (WindowInspector.TryGetIdentity(id.Hwnd) == id) { WindowController.PostCloseAsync(id.Hwnd); }
        };
        strip.TabDetachRequested += id => dispatch(new DetachTabRequested(cmd.GroupId, id));
        strip.MaximizeToggleRequested += () => ToggleMaximize(cmd.GroupId);
        strip.StripDragStarted += (_, _) => BeginStripDrag(cmd.GroupId);
        strip.StripDragMoved += MoveStripDrag;
        strip.StripDragEnded += EndStripDrag;

        strips[cmd.GroupId] = strip;
        strip.UpdateState(BuildViewModel(cmd.GroupId, cmd.Tabs, cmd.ActiveWindow));
        strip.SetZOrderAbove(cmd.AnchorWindow.Hwnd);
        strip.SetVisible(true);
    }

    private void ToggleMaximize(Guid groupId)
    {
        TabGroup? group = getState().FindGroupById(groupId);
        if (group is null) { return; }
        TabMember active = group.ActiveMember;
        dispatch(new ToggleGroupMaximizeRequested(groupId, active.WorkArea, active.Dpi));
    }

    private void BeginStripDrag(Guid groupId)
    {
        TabGroup? group = getState().FindGroupById(groupId);
        if (group is null) { return; }
        if (WindowInspector.TryGetExtendedFrameBounds(group.ActiveWindow.Hwnd) is not { } bounds) { return; }
        (int cx, int cy) = WindowInspector.GetCursorPosition();
        _activeStripDrag = (groupId, cx - bounds.Left, cy - bounds.Top, bounds);
        dispatch(new DragStarted(group.ActiveWindow));
    }

    private void MoveStripDrag(int screenX, int screenY)
    {
        if (_activeStripDrag is not { } drag) { return; }
        TabGroup? group = getState().FindGroupById(drag.GroupId);
        if (group is null) { _activeStripDrag = null; return; }

        int left = screenX - drag.OffsetX;
        int top = screenY - drag.OffsetY;
        PixelRect next = new(left, top, left + drag.StartBounds.Width, top + drag.StartBounds.Height);
        nint hwnd = group.ActiveWindow.Hwnd;
        uint dpi = WindowInspector.GetWindowDpi(hwnd);
        PixelRect workArea = WindowInspector.GetMonitorWorkArea(hwnd);
        StripPlacementResult placement = StripGeometry.ComputeDocked(next, workArea, dpi);
        windows.MoveWindowAsync(hwnd, placement.NudgedWindowRect ?? next);
        if (strips.TryGetValue(drag.GroupId, out ITabStrip? strip))
        {
            strip.SetBounds(placement.StripRect, dpi);
            strip.SetZOrderAbove(hwnd);
        }
    }

    private void EndStripDrag()
    {
        if (_activeStripDrag is not { } drag) { return; }
        _activeStripDrag = null;
        TabGroup? group = getState().FindGroupById(drag.GroupId);
        if (group is null) { return; }
        nint hwnd = group.ActiveWindow.Hwnd;
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } bounds)
        {
            dispatch(new DragEnded(group.ActiveWindow, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd)));
        }
    }

    private void MoveStrip(MoveStripCommand cmd)
    {
        if (strips.TryGetValue(cmd.GroupId, out ITabStrip? strip))
        {
            strip.SetBounds(cmd.Bounds, cmd.Dpi);
            strip.SetZOrderAbove(cmd.AnchorWindow.Hwnd);
        }
    }

    private void UpdateStripTabs(UpdateStripTabsCommand cmd)
    {
        if (strips.TryGetValue(cmd.GroupId, out ITabStrip? strip))
        {
            strip.UpdateState(BuildViewModel(cmd.GroupId, cmd.Tabs, cmd.ActiveWindow));
        }
    }

    private void RestoreInactive(RestoreInactiveCommand cmd)
    {
        TabGroup? group = getState().FindGroupByWindow(cmd.Target);
        if (group is not null) { coordinator.BeginRestoreBehind(cmd.Target, group.ActiveWindow, cmd.Bounds); }
    }

    private void ActivateTarget(WindowIdentity target)
    {
        TabGroup? group = getState().FindGroupByWindow(target);
        if (group is null) { return; }
        if (group.ActiveWindow == target)
        {
            _ = WindowController.ActivateWindow(target.Hwnd);
            return;
        }

        coordinator.BeginSwitch(group.Id, target, group.ActiveMember.Bounds);
    }

    private TabStripViewModel BuildViewModel(Guid groupId, IReadOnlyList<TabMember> members, WindowIdentity active)
    {
        TabGroup? group = getState().FindGroupById(groupId);
        List<TabStripItem> items = [.. members.Select(m => new TabStripItem(m.Identity, m.Title, m.Identity == active))];
        return new TabStripViewModel(groupId, items, group?.DisplayMode == GroupDisplayMode.GroupMaximized);
    }
}
