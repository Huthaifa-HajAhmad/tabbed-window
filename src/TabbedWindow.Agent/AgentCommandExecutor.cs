using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>
/// Executes typed <see cref="EffectCommand"/> items returned by the pure Core reducer
/// against Win32 windows, Composition tab strips, PendingCoordinator, icons, and the journal.
/// </summary>
internal sealed class AgentCommandExecutor(
    DispatcherQueueHost dispatcher,
    WindowController windows,
    RecoveryJournal journal,
    PendingCoordinator coordinator,
    AppIconExtractor icons,
    WindowLifecycleBridge lifecycle,
    Func<StripVisualOptions> getVisualOptions,
    Dictionary<Guid, ITabStrip> strips,
    Func<AppState> getState,
    Action<WindowEvent> dispatch,
    Action<Guid, GroupAction, PixelRect> onGroupAction,
    Action<WindowIdentity, Guid> onTearOffCooldown,
    TabDragCoordinator tabDrag,
    Action<Guid, WindowIdentity, TabContextAction, string?> onTabContextAction)
{
    private (Guid GroupId, int OffsetX, int OffsetY, PixelRect StartBounds)? _activeStripDrag;

    public void Execute(EffectCommand command)
    {
        if (TryExecuteStripCommand(command)) { return; }
        ExecuteWindowCommand(command);
    }

    private bool TryExecuteStripCommand(EffectCommand command)
    {
        switch (command)
        {
            case CreateStripCommand c: CreateStrip(c); return true;
            case MoveStripCommand c: MoveStrip(c); return true;
            case UpdateStripTabsCommand c: UpdateStripTabs(c); return true;
            case ShowStripCommand c:
                if (strips.TryGetValue(c.GroupId, out ITabStrip? s)) { s.SetZOrderAbove(c.AnchorWindow.Hwnd); s.SetVisible(true); }
                return true;
            case RaiseStripCommand c:
                if (strips.TryGetValue(c.GroupId, out ITabStrip? r)) { r.SetZOrderAbove(c.AnchorWindow.Hwnd); }
                return true;
            case HideStripCommand c:
                if (strips.TryGetValue(c.GroupId, out ITabStrip? h)) { h.SetVisible(false); }
                return true;
            case DestroyStripCommand c: DestroyStrip(c.GroupId); return true;
            default: return false;
        }
    }

    private void ExecuteWindowCommand(EffectCommand command)
    {
        switch (command)
        {
            case MoveWindowCommand c: windows.MoveWindowAsync(c.Target.Hwnd, c.Bounds); break;
            case RestoreForGroupMaximizeCommand c: windows.MoveWindowAsync(c.Target.Hwnd, c.MaximizedBounds); break;
            case StackBehindCommand c:
                if (!WindowInspector.IsWindowMinimized(c.Inactive.Hwnd)) { windows.StackBehindAsync(c.Inactive.Hwnd, c.Active.Hwnd, c.Bounds); }
                break;
            case MinimizeWindowCommand c:
                if (!WindowInspector.IsWindowMinimized(c.Target.Hwnd)) { lifecycle.MarkAgentMinimize(c.Target.Hwnd); }
                windows.MinimizeInactiveAsync(c.Target.Hwnd);
                break;
            case RestoreWindowCommand c: lifecycle.MarkAgentRestore(c.Target.Hwnd); WindowController.ShowNoActivateAsync(c.Target.Hwnd); break;
            case RestoreInactiveCommand c: lifecycle.MarkAgentRestore(c.Target.Hwnd); RestoreInactive(c); break;
            case ActivateWindowCommand c: ActivateTarget(c.Target); break;
            case ModalBlockedFeedbackCommand c: ShowModalBlockedFeedback(c.GroupId, c.ActiveWindow.Hwnd); break;
            case WriteJournalCommand c: journal.Save(c.Groups); break;
        }
    }

    private void DestroyStrip(Guid groupId)
    {
        if (strips.Remove(groupId, out ITabStrip? dead))
        {
            dead.Dispose();
            tabDrag.Hide(); // The strip can end while one of its tabs is being dragged.
            if (strips.Count == 0) { dispatcher.TrimGraphicsMemory(); }
        }
    }

    public void OnIconReady(string iconKey, IconBitmapData? bitmap)
    {
        foreach (ITabStrip strip in strips.Values) { strip.SetIconBitmap(iconKey, bitmap); }
    }

    public void ClearExpiredNotices()
    {
        foreach (ITabStrip strip in strips.Values)
        {
            if (strip is NativeStripWindow native) { native.ClearExpiredNotice(); }
        }
    }

    public void RepairAllZOrders()
    {
        foreach (TabGroup group in getState().Groups)
        {
            if (!group.ShouldHideStrip && strips.TryGetValue(group.Id, out ITabStrip? strip))
            {
                strip.SetZOrderAbove(group.ActiveWindow.Hwnd);
            }
        }
    }

    public void CloseTab(Guid groupId, WindowIdentity id)
    {
        TabGroup? group = getState().FindGroupById(groupId);
        if (group?.FindMember(id)?.IsPinned == true) { ShowNotice(groupId, "Tab is pinned — unpin to close", 1800); return; }
        if (group is not null && WindowEligibilityInspector.HasActiveModalDialog(id.Hwnd, out _))
        {
            ShowModalBlockedFeedback(groupId, id.Hwnd);
            return;
        }

        if (WindowInspector.TryGetIdentity(id.Hwnd) == id) { WindowController.PostCloseAsync(id.Hwnd); }
    }

    public void TearOffTab(Guid groupId, WindowIdentity id, int screenX, int screenY)
    {
        TabGroup? group = getState().FindGroupById(groupId);
        if (group is null || group.FindMember(id) is not { } member) { return; }
        if (group.IsModalBlocked || WindowEligibilityInspector.HasActiveModalDialog(group.ActiveWindow.Hwnd, out _))
        {
            ShowModalBlockedFeedback(groupId, group.ActiveWindow.Hwnd);
            return;
        }

        dispatch(new DetachTabRequested(groupId, id));
        if (WindowInspector.TryGetIdentity(id.Hwnd) != id) { return; }

        PixelRect work = WindowInspector.GetMonitorWorkArea(id.Hwnd);
        int w = Math.Min(Math.Max(200, member.Bounds.Width), Math.Max(200, work.Width));
        int h = Math.Min(Math.Max(140, member.Bounds.Height), Math.Max(140, work.Height));
        int left = Math.Clamp(screenX - (w / 2), work.Left, Math.Max(work.Left, work.Right - w));
        int top = Math.Clamp(screenY - 16, work.Top, Math.Max(work.Top, work.Bottom - h));
        PixelRect targetRect = new(left, top, left + w, top + h);
        if (WindowInspector.IsWindowMinimized(id.Hwnd))
        {
            lifecycle.MarkAgentRestore(id.Hwnd);
            windows.RestoreNoActivateAsync(id.Hwnd, targetRect);
        }
        else
        {
            windows.MoveWindowAsync(id.Hwnd, targetRect);
        }
        _ = WindowController.ActivateWindow(id.Hwnd);
        onTearOffCooldown(id, groupId);
    }

    public void ShowNotice(Guid groupId, string message, int durationMs = 2000)
    {
        if (strips.TryGetValue(groupId, out ITabStrip? strip)) { strip.ShowNotice(message, durationMs); }
    }

    private void CreateStrip(CreateStripCommand cmd)
    {
        StripVisualOptions visual = getVisualOptions();
        NativeStripWindow strip = new(dispatcher, cmd.Bounds, cmd.Dpi, visual.BackdropTier);
        strip.ApplyVisualOptions(visual);
        strip.TabSelected += id => dispatch(new SwitchTabRequested(cmd.GroupId, id));
        strip.TabCloseRequested += id => CloseTab(cmd.GroupId, id);
        strip.TabTearOffRequested += (id, x, y) => TearOffTab(cmd.GroupId, id, x, y);
        strip.TabDraggedOutside += tabDrag.Hover;
        strip.TabDragOutsideEnded += tabDrag.Hide;
        strip.TabDropHandler = tabDrag.TryDrop;
        strip.TabReorderRequested += (id, newIndex) => dispatch(new ReorderTabRequested(cmd.GroupId, id, newIndex));
        strip.TabContextActionRequested += (id, action, arg) => onTabContextAction(cmd.GroupId, id, action, arg);
        strip.GroupActionRequested += (action, anchor) => onGroupAction(cmd.GroupId, action, anchor);
        strip.MaximizeToggleRequested += () => ToggleMaximize(cmd.GroupId);
        strip.StripDragStarted += (_, _) => BeginStripDrag(cmd.GroupId);
        strip.StripDragMoved += MoveStripDrag;
        strip.StripDragEnded += EndStripDrag;

        strips[cmd.GroupId] = strip;
        strip.UpdateState(BuildViewModel(cmd.GroupId, cmd.Tabs, cmd.ActiveWindow, strip));
        strip.SetZOrderAbove(cmd.AnchorWindow.Hwnd);
        strip.SetVisible(true);
    }

    private void ShowModalBlockedFeedback(Guid groupId, nint ownerHwnd)
    {
        if (WindowEligibilityInspector.HasActiveModalDialog(ownerHwnd, out nint popup) && popup != 0)
        {
            _ = WindowController.ActivateWindow(popup);
            WindowController.FlashWindowOnce(popup);
        }
        else
        {
            WindowController.FlashWindowOnce(ownerHwnd);
        }

        ShowNotice(groupId, "Finish the open dialog first", 2000);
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
        if (group is null || WindowInspector.TryGetExtendedFrameBounds(group.ActiveWindow.Hwnd) is not { } bounds) { return; }
        if (!WindowEligibilityInspector.TryGetCursorPosition(out int cx, out int cy)) { return; }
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
        StripPlacementResult placement = StripGeometry.ComputeDocked(next, workArea, dpi, getState().StripGapDips, getState().StripHeightDips);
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
        if (getState().FindGroupById(drag.GroupId) is not { } group) { return; }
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
            strip.UpdateState(BuildViewModel(cmd.GroupId, cmd.Tabs, cmd.ActiveWindow, strip));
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
        if (group is null || group.ActiveWindow == target)
        {
            if (WindowInspector.TryGetIdentity(target.Hwnd) == target) { _ = WindowController.ActivateWindow(target.Hwnd); }
            return;
        }
        coordinator.BeginSwitch(group.Id, target, group.ActiveMember.Bounds);
    }

    private TabStripViewModel BuildViewModel(Guid groupId, IReadOnlyList<TabMember> members, WindowIdentity active, ITabStrip strip)
    {
        TabGroup? group = getState().FindGroupById(groupId);
        List<TabStripItem> items = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            TabMember m = members[i];
            IconBitmapData? bmp = icons.GetOrRequest(m.Identity.Hwnd, out string iconKey);
            if (bmp is not null) { strip.SetIconBitmap(iconKey, bmp); }
            items.Add(new TabStripItem(m.Identity, m.DisplayTitle, m.Identity == active, m.IsUnresponsive, iconKey, m.IsPinned, m.AccentColorHex, m.AutoGroupedRuleName));
        }

        return new TabStripViewModel(groupId, items, group?.DisplayMode == GroupDisplayMode.GroupMaximized);
    }
}
