//
//  IslandWindowManager.cs
//  OpenClicky (Windows port of NotchHUD.swift's NotchHUDManager)
//
//  One island per monitor, hanging from the top centre (below a taskbar docked at the top) or as a
//  drawer on a screen edge. The pointer comes out of the primary monitor's island. Hover is polled
//  from the cursor position every 50 ms (as on the Mac, where onHover is unreliable in a non-key
//  panel); a click anywhere outside closes a pinned panel or the composer. The composer opens on
//  the island under the pointer with the keyboard and hands it back to the previous window.
//

using System.ComponentModel;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Plugins.ClipboardList;
using OpenClicky.Windows.Plugins.CodingAgents;
using OpenClicky.Windows.Plugins.Media;

namespace OpenClicky.Windows.Island;

public sealed class IslandWindowManager : IDisposable
{
    private sealed record Instance(string DeviceName, IslandModel Model, IslandWindow Window);

    private readonly IslandCompanionModel hub;
    private readonly OverlayModel? overlayModel;
    private readonly IScreens screens;
    private readonly Preferences? preferences;
    private readonly Dispatcher dispatcher;
    private readonly List<Instance> instances = new();
    /// <summary>The island's default component, order and plugins (none without preferences: every plugin off).</summary>
    private readonly IslandComponentSettings? componentSettings;
    private readonly List<IDisposable> componentSettingsObservations = [];
    /// <summary>The island's style and hover direction (none without preferences: the defaults).</summary>
    private readonly IslandAppearanceSettings? appearance;
    private readonly DispatcherTimer hoverPollTimer;
    private bool isShown;
    private bool wasMouseButtonDown;
    private HUDPlacement placement;

    public IslandWindowManager(IslandCompanionModel hub, OverlayModel? overlayModel, IScreens screens, Preferences? preferences = null)
    {
        this.hub = hub;
        this.overlayModel = overlayModel;
        this.screens = screens;
        this.preferences = preferences;
        dispatcher = Dispatcher.CurrentDispatcher;
        placement = HUDPlacements.FromRawValue(preferences?.GetString(HUDPlacements.DefaultsKey));
        hub.Placement = placement;
        hoverPollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) => PollHover(), dispatcher);
        hoverPollTimer.Stop();

        hub.PropertyChanged += OnHubPropertyChanged;
        hub.OpenComposerRequested += OpenTextComposer;
        hub.CloseComposerRequested += CloseTextComposer;
        hub.OpenPanelRequested += OpenPanel;
        hub.DismissPanelsRequested += DismissPanels;
        hub.FocusTourFieldRequested += FocusTourField;
        hub.PlacementChangeRequested += SetPlacement;
        screens.DisplaysChanged += OnDisplaysChanged;
        // A plugin switched on, the default or order changed, or one of home's columns turned on or off in Settings: every
        // island picks again (and home resizes).
        if (preferences is not null)
        {
            componentSettings = new IslandComponentSettings(preferences);
            foreach (var key in IslandComponentSettings.Keys.Union(IslandHomeLayout.Keys))
            {
                componentSettingsObservations.Add(preferences.Observe(key, () => dispatcher.BeginInvoke(() =>
                {
                    foreach (var instance in instances) instance.Model.RefreshComponentSettings();
                    SyncPluginStores();
                })));
            }
            // The style (Settings → Island): graphite by default since 0.13.1, a profile still on black moves to it once.
            IslandLooks.ResetToBlackOnce(preferences);
            IslandLooks.MoveToGraphiteOnce(preferences);
            appearance = new IslandAppearanceSettings(preferences);
            componentSettingsObservations.Add(appearance.Observe(() => dispatcher.BeginInvoke(ApplyAppearance)));
            // Screen privacy (0.13.2): a closed eye in the open panel while Pley does not look at the screen.
            componentSettingsObservations.Add(preferences.Observe(IslandModel.ScreenPausedPreferenceKey, () => dispatcher.BeginInvoke(ApplyScreenPaused)));
        }
        // The playing track is a moment of its own (Now playing on and something plays).
        MediaIslandView.Store.Changed += OnMediaChanged;
        SyncPluginStores();
        if (overlayModel is not null)
        {
            overlayModel.DockTarget = () => (DockPoint, DockScreenFrame);
        }
    }

    public IReadOnlyList<IslandWindow> Windows => instances.Select(instance => instance.Window).ToList();

    // MARK: - Geometry

    /// <summary>The island's geometry on a monitor, in that monitor's DIPs. At the top it hangs from the work area's top
    /// edge, so a taskbar docked at the top stays visible above it (the Mac covers its menu bar band instead).</summary>
    public static IslandGeometry GeometryFor(ScreenInfo screen, HUDPlacement placement)
    {
        var bounds = screen.BoundsInDipsRect();
        var workArea = screen.WorkAreaInDipsRect();
        if (placement.IsSideDrawer()) return IslandGeometry.ForScreen(bounds, workArea, placement);
        var top = Math.Max(bounds.Top, workArea.Top);
        var hangingFrame = new ScreenRect(bounds.Left, top, bounds.Width, bounds.Bottom - top);
        return IslandGeometry.VirtualNotch(hangingFrame, workArea);
    }

    private Instance? PrimaryInstance
    {
        get
        {
            var primary = screens.Primary();
            return instances.FirstOrDefault(instance => instance.DeviceName == primary?.DeviceName) ?? instances.FirstOrDefault();
        }
    }

    /// <summary>Where the pointer comes out of the island (the primary island), physical pixels.</summary>
    public ScreenPoint DockPoint
    {
        get
        {
            if (PrimaryInstance is { } primaryInstance)
            {
                return primaryInstance.Window.Screen.DipsToPixels(primaryInstance.Model.Layout.DockPoint);
            }
            var primary = screens.Primary();
            if (primary is null) return ScreenPoint.Zero;
            return primary.DipsToPixels(new IslandLayout(GeometryFor(primary, placement), placement).DockPoint);
        }
    }

    /// <summary>Where the tour card's main button sits (NotchHUDManager.tourPrimaryButtonLocation): the card's
    /// button column is at its right edge, the main button above the quiet one. Physical pixels; null without a card.</summary>
    public (ScreenPoint Location, ScreenRect DisplayFrame)? TourPrimaryButtonLocation()
    {
        if (PrimaryInstance is not { } primaryInstance || primaryInstance.Model.Expansion != IslandExpansion.Tour) return null;
        var island = primaryInstance.Window.IslandRectInPixels(0);
        var scale = primaryInstance.Window.Screen.Scale;
        var location = new ScreenPoint(island.Right - (24 + 43) * scale, island.Top + island.Height * 0.42);
        return (location, primaryInstance.Window.Screen.FrameInPixels());
    }

    /// <summary>The monitor the pointer comes out on, physical pixels.</summary>
    public ScreenRect DockScreenFrame => (PrimaryInstance?.Window.Screen ?? screens.Primary())?.FrameInPixels() ?? ScreenRect.Empty;

    private Instance? InstanceUnderPointer
    {
        get
        {
            var cursor = FloatingWindowSupport.CursorPixel();
            return instances.FirstOrDefault(instance => instance.Window.Screen.Bounds.Contains(cursor)) ?? PrimaryInstance;
        }
    }

    // MARK: - Showing

    public void Show()
    {
        isShown = true;
        SyncInstancesWithScreens();
        foreach (var instance in instances)
        {
            if (!instance.Window.IsVisible) instance.Window.Show();
        }
        hoverPollTimer.Start();
    }

    public void Hide()
    {
        isShown = false;
        hoverPollTimer.Stop();
        foreach (var instance in instances) instance.Window.Hide();
    }

    /// <summary>Opens the full panel on the island under the pointer and keeps it open.</summary>
    public void OpenPanel() => InstanceUnderPointer?.Model.OpenPinned();

    /// <summary>Closes every island (the demo; the tray's other items).</summary>
    public void CloseAll()
    {
        foreach (var instance in instances) instance.Model.Close();
    }

    private void DismissPanels()
    {
        foreach (var instance in instances.Where(instance => instance.Model.Expansion == IslandExpansion.Full)) instance.Model.Dismiss();
    }

    private void SetPlacement(HUDPlacement newPlacement)
    {
        if (placement == newPlacement) return;
        placement = newPlacement;
        preferences?.Set(HUDPlacements.DefaultsKey, newPlacement.RawValue());
        foreach (var instance in instances)
        {
            instance.Model.Close();
            instance.Model.Placement = newPlacement;
            instance.Model.Geometry = GeometryFor(instance.Window.Screen, newPlacement);
            instance.Window.UpdateScreen(instance.Window.Screen);
        }
    }

    // MARK: - Screens

    private void OnDisplaysChanged() => dispatcher.BeginInvoke(SyncInstancesWithScreens);

    /// <summary>Creates an island for every monitor and drops the ones whose monitor went away.</summary>
    private void SyncInstancesWithScreens()
    {
        var allScreens = screens.All();
        var liveNames = allScreens.Select(screen => screen.DeviceName).ToHashSet();
        foreach (var gone in instances.Where(instance => !liveNames.Contains(instance.DeviceName)).ToList())
        {
            gone.Window.Close();
            instances.Remove(gone);
        }
        var primary = screens.Primary();
        foreach (var screen in allScreens)
        {
            var geometry = GeometryFor(screen, placement);
            if (instances.FirstOrDefault(instance => instance.DeviceName == screen.DeviceName) is { } existing)
            {
                if (existing.Model.Geometry != geometry) existing.Model.Geometry = geometry;
                existing.Window.UpdateScreen(screen);
                continue;
            }
            var model = new IslandModel(geometry, placement, componentSettings: componentSettings);
            if (appearance is not null)
            {
                model.Look = appearance.Look;
                model.PeekDirection = appearance.PeekDirection;
            }
            model.Badge = badgeTracker.Current(hub.EngineWarning is not null || hub.EngineBlockedPillLabel is not null);
            model.IsScreenPaused = IsScreenPaused;
            model.SetBusy(hub.IsBusy);
            model.SetSpeaking(hub.IsSpeaking);
            model.SetCompactDetailLine(hub.HasCompactDetailLine);
            model.SetConnectPrompt(hub.ConnectPrompt);
            model.SetPermissionPrompt(hub.PermissionPrompt);
            model.SetTourCard(hub.TourCard);
            model.SetCaption(hub.CaptionText);
            model.SetContext(CurrentContext());
            var window = new IslandWindow(model, hub, screen);
            var instance = new Instance(screen.DeviceName, model, window);
            instances.Add(instance);
            var lastExpansion = model.Expansion;
            model.PropertyChanged += (_, eventArgs) =>
            {
                if (eventArgs.PropertyName != nameof(IslandModel.Expansion) || model.Expansion == lastExpansion) return;
                var before = lastExpansion;
                lastExpansion = model.Expansion;
                OnIslandExpansionChanged(instance, before, lastExpansion);
            };
            if (isShown) window.Show();
        }
    }

    // MARK: - Mirroring the shared state

    private void OnHubPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        switch (eventArgs.PropertyName)
        {
            case nameof(IslandCompanionModel.VoiceState):
            case nameof(IslandCompanionModel.AgentActivityText):
            case nameof(IslandCompanionModel.LastTranscript):
                foreach (var instance in instances)
                {
                    instance.Model.SetBusy(hub.IsBusy);
                    instance.Model.SetSpeaking(hub.IsSpeaking);
                    instance.Model.SetCompactDetailLine(hub.HasCompactDetailLine);
                }
                break;
            case nameof(IslandCompanionModel.IslandContext):
                ApplyIslandContext();
                break;
            case nameof(IslandCompanionModel.ConnectPrompt):
                foreach (var instance in instances) instance.Model.SetConnectPrompt(hub.ConnectPrompt);
                break;
            case nameof(IslandCompanionModel.PermissionPrompt):
                foreach (var instance in instances) instance.Model.SetPermissionPrompt(hub.PermissionPrompt);
                break;
            case nameof(IslandCompanionModel.TourCard):
                foreach (var instance in instances) instance.Model.SetTourCard(hub.TourCard);
                break;
            case nameof(IslandCompanionModel.CaptionText):
                foreach (var instance in instances) instance.Model.SetCaption(hub.CaptionText);
                break;
            case nameof(IslandCompanionModel.IsSayingGoodbye):
                if (hub.IsSayingGoodbye) foreach (var instance in instances) instance.Model.BeginGoodbye();
                break;
        }
        if (eventArgs.PropertyName is nameof(IslandCompanionModel.AgentCardStatus) or nameof(IslandCompanionModel.AgentCardThreadId)
            or nameof(IslandCompanionModel.AgentActivityText) or nameof(IslandCompanionModel.EngineWarning)
            or nameof(IslandCompanionModel.EngineBlockedPillLabel) or nameof(IslandCompanionModel.IslandContext))
        {
            UpdateBadges();
        }
    }

    // MARK: - The handle's status dot (0.13.1)

    private readonly IslandBadgeTracker badgeTracker = new();

    /// <summary>A finished agent's result waits until a panel opens (violet); the dictation engine that cannot run needs
    /// the person (amber).</summary>
    private bool IsScreenPaused => preferences?.GetBool(IslandModel.ScreenPausedPreferenceKey) ?? false;

    private void ApplyScreenPaused()
    {
        var paused = IsScreenPaused;
        foreach (var instance in instances) instance.Model.IsScreenPaused = paused;
    }

    private void UpdateBadges()
    {
        var isRunning = (hub.IslandContext.AgentActivityText ?? hub.AgentActivityText) is not null;
        badgeTracker.ObserveAgent(hub.AgentCardThreadId, hub.AgentCardStatus, isRunning);
        if (instances.Any(instance => instance.Model.Expansion == IslandExpansion.Full)) badgeTracker.MarkSeen();
        var needsAction = hub.EngineWarning is not null || hub.EngineBlockedPillLabel is not null;
        var badge = badgeTracker.Current(needsAction);
        foreach (var instance in instances) instance.Model.Badge = badge;
    }

    /// <summary>A panel opened (the result has been seen) or closed under the pointer (it must not open again by itself
    /// until the pointer has left the handle: the hysteresis of 0.13.1).</summary>
    private void OnIslandExpansionChanged(Instance instance, IslandExpansion before, IslandExpansion after)
    {
        if (after == IslandExpansion.Full && badgeTracker.HasUnread) UpdateBadges();
        if (before == IslandExpansion.Full && after is IslandExpansion.Collapsed or IslandExpansion.Peek
            && restIntents.TryGetValue(instance.Model, out var intent))
        {
            intent.HoldUntilExit();
            instance.Model.SetRestOpen(false);
        }
    }

    // MARK: - Hover and clicks

    private void PollHover()
    {
        var cursor = FloatingWindowSupport.CursorPixel();
        var isInsideAnyIsland = false;
        foreach (var instance in instances)
        {
            var model = instance.Model;
            if (model.IsInvisible)
            {
                model.SetHovering(false);
                continue;
            }
            // A drag that ended without telling the island (a cancelled drag, a torn-down destination) must not leave it
            // open: no button down means no drag.
            if ((model.IsDragHovering || model.IsDraggingOut) && !FloatingWindowSupport.IsAnyMouseButtonDown())
            {
                model.SetDragHovering(false);
                model.SetDragOut(false);
            }
            if (!PollRest(instance, cursor))
            {
                var hoverMargin = model.Expansion is IslandExpansion.Collapsed or IslandExpansion.Peek ? 6 : 14;
                var isHovering = instance.Window.IslandRectInPixels(hoverMargin).Contains(cursor);
                model.SetHovering(isHovering);
            }
            if (instance.Window.IslandRectInPixels(0).Contains(cursor)) isInsideAnyIsland = true;
        }

        // A click anywhere outside the islands closes a pinned-open panel or the composer.
        var isMouseButtonDown = FloatingWindowSupport.IsAnyMouseButtonDown();
        if (isMouseButtonDown && !wasMouseButtonDown && !isInsideAnyIsland)
        {
            foreach (var instance in instances.Where(instance => instance.Model.Expansion == IslandExpansion.Full)) instance.Model.Close();
            CloseTextComposer();
        }
        wasMouseButtonDown = isMouseButtonDown;
    }

    // MARK: - Opening on rest (0.12.9)

    private readonly Dictionary<IslandModel, IslandHoverIntent> restIntents = [];
    private readonly System.Diagnostics.Stopwatch restClock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>
    /// The island opens when the pointer rests on its handle, not when it brushes past (IslandHoverIntent): nothing for
    /// 150 ms, then a violet gauge fills in the handle, then the panel opens. Returns false when the old hover applies:
    /// "open on rest" switched off, or the island already showing something else (pinned, busy, a card).
    /// </summary>
    private bool PollRest(Instance instance, PixelPoint cursor)
    {
        var model = instance.Model;
        if (!restIntents.TryGetValue(model, out var intent)) restIntents[model] = intent = new IslandHoverIntent();
        intent.OpensOnRest = preferences?.GetBool(IslandHoverIntent.OpensOnRestKey, defaultValue: true) ?? true;
        intent.DelaySeconds = IslandHoverIntent.DelayFor(preferences?.GetString(IslandHoverIntent.RestDelayKey));
        if (!intent.OpensOnRest)
        {
            model.SetRestOpen(false);
            model.SetRestProgress(0);
            return false;
        }

        if (intent.ShouldOpen)
        {
            // Open after a rest: it stays while the pointer is over the panel (with the usual margin), then settles.
            var staysOver = instance.Window.IslandRectInPixels(14).Contains(cursor);
            model.SetHovering(staysOver);
            if (!staysOver)
            {
                intent.Close();
                model.SetRestOpen(false);
            }
            return true;
        }
        if (model.Expansion is not (IslandExpansion.Collapsed or IslandExpansion.Peek)) return false;

        var scale = Math.Max(0.5, instance.Window.PixelScale);
        var inZone = instance.Window.RestZoneInPixels().Contains(cursor);
        var before = intent.Phase;
        var phase = intent.Update(new IslandHoverSample(
            restClock.Elapsed.TotalSeconds, inZone, cursor.X / scale, cursor.Y / scale,
            FloatingWindowSupport.IsAnyMouseButtonDown(),
            IsFullScreenAppInFront: inZone && before is IslandHoverPhase.Resting && FullScreenApp.IsInFront(),
            IsBlocked: model.IsSetupInProgress || model.IsComposerOpen || model.IsSpeaking));
        model.SetRestProgress(phase == IslandHoverPhase.Charging ? intent.Progress : 0);
        if (phase != before)
        {
            if (phase == IslandHoverPhase.Intent && before == IslandHoverPhase.Resting) AppLog.Write("island: rest start");
            else if (phase == IslandHoverPhase.Open) AppLog.Write($"island: rest open after {intent.DelaySeconds * 1000:0} ms");
            else if (intent.LastCancelReason is { } reason && before is IslandHoverPhase.Intent or IslandHoverPhase.Charging)
                AppLog.Write($"island: rest cancel ({reason})");
        }
        if (phase == IslandHoverPhase.Open)
        {
            model.SetRestOpen(true);
            model.SetHovering(true);
        }
        else model.SetHovering(false);
        return true;
    }

    // MARK: - Composer (Ctrl tapped twice)

    private void OpenTextComposer()
    {
        if (InstanceUnderPointer is not { } instance) return;
        if (instances.Any(candidate => candidate.Model.IsComposerOpen)) return;
        // The window's content switches to the composer and takes the keyboard (IslandWindow.FocusComposerSoon).
        instance.Model.OpenComposer();
    }

    /// <summary>Closes the composer everywhere and hands the keyboard back to the window that had it.</summary>
    private void CloseTextComposer()
    {
        if (!instances.Any(instance => instance.Model.IsComposerOpen)) return;
        foreach (var instance in instances)
        {
            var hadKeyboard = instance.Window.HasKeyboard;
            instance.Model.CloseComposer();
            if (hadKeyboard) instance.Window.ReturnKeyboard();
        }
    }

    private void FocusTourField()
    {
        if (PrimaryInstance is { } primaryInstance && primaryInstance.Model.Expansion == IslandExpansion.Tour) primaryInstance.Window.FocusTourField();
    }

    /// <summary>The plugins that read something in the background follow their switches (NotchHUDManager.syncOptionalComponents):
    /// the Coding agents' slow poll feeds the peek line, and Now playing asks the media sessions only while it is on.</summary>
    private void SyncPluginStores()
    {
        var enabled = componentSettings?.EnabledPlugins ?? [];
        AgentsIslandView.SetEnabled(enabled.Contains(IslandPluginRegistry.AgentsId));
        MediaIslandView.Store.SetEnabled(enabled.Contains(IslandPluginRegistry.MediaId));
        // The clipboard list catches copies from the moment it is on, not only while it shows.
        ClipboardIslandView.Store.SetEnabled(enabled.Contains(IslandPluginRegistry.ClipboardId));
    }

    /// <summary>The style or the hover's direction changed in Settings: every island follows.</summary>
    private void ApplyAppearance()
    {
        if (appearance is null) return;
        foreach (var instance in instances)
        {
            instance.Model.Look = appearance.Look;
            instance.Model.PeekDirection = appearance.PeekDirection;
        }
    }

    // MARK: - The slot's moment

    /// <summary>Ticks once a second while a landed take's transcript window runs, so it ends on time.</summary>
    private DispatcherTimer? landedTranscriptTimer;

    private bool isMediaPlaying;

    private void OnMediaChanged()
    {
        if (MediaIslandView.Store.IsPlaying == isMediaPlaying) return;
        isMediaPlaying = MediaIslandView.Store.IsPlaying;
        ApplyIslandContext();
    }

    /// <summary>The companion's moment, with the time now and whether music plays.</summary>
    private IslandContext CurrentContext() => hub.IslandContext with { Now = DateTimeOffset.Now, IsMediaPlaying = isMediaPlaying };

    /// <summary>Every island gets the moment, with the time now; a landed take keeps the clock running until its window ends.</summary>
    private void ApplyIslandContext()
    {
        var context = CurrentContext();
        foreach (var instance in instances) instance.Model.SetContext(context);
        var isInLandedWindow = !context.IsTakeLive && context.TakeLandedAt is { } landedAt && context.Now - landedAt < IslandContext.LandedTranscriptWindow;
        if (isInLandedWindow && landedTranscriptTimer is null)
        {
            landedTranscriptTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => ApplyIslandContext(), dispatcher);
            landedTranscriptTimer.Start();
        }
        else if (!isInLandedWindow && landedTranscriptTimer is not null)
        {
            landedTranscriptTimer.Stop();
            landedTranscriptTimer = null;
        }
    }

    public void Dispose()
    {
        hoverPollTimer.Stop();
        landedTranscriptTimer?.Stop();
        MediaIslandView.Store.Changed -= OnMediaChanged;
        MediaIslandView.Store.SetEnabled(false);
        ClipboardIslandView.Store.SetEnabled(false);
        foreach (var observation in componentSettingsObservations) observation.Dispose();
        componentSettingsObservations.Clear();
        hub.PropertyChanged -= OnHubPropertyChanged;
        hub.OpenComposerRequested -= OpenTextComposer;
        hub.CloseComposerRequested -= CloseTextComposer;
        hub.OpenPanelRequested -= OpenPanel;
        hub.DismissPanelsRequested -= DismissPanels;
        hub.FocusTourFieldRequested -= FocusTourField;
        hub.PlacementChangeRequested -= SetPlacement;
        screens.DisplaysChanged -= OnDisplaysChanged;
        foreach (var instance in instances) instance.Window.Close();
        instances.Clear();
    }
}
