using BeastieBuddy.Data;
using BeastieBuddy.Localization;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Common.Math;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.ReadOnly;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BeastieBuddy.Windows;

/// <summary>Observes mouse clicks on visible monster names in the game's MonsterNote addon.</summary>
internal sealed unsafe class NativeHuntingLog : IDisposable
{
    private const string AddonName = "MonsterNote";
    private readonly IFramework framework;
    private readonly IGameGui gameGui;
    private readonly Configuration config;
    private readonly Task<HuntingLogIndex?> indexTask;
    private HuntingLogIndex? Index => IndexStartup<MapLocationIndex, HuntingLogIndex>.Ready(indexTask);
    private bool loadingReported;
    private readonly Action<HuntingLogTarget> onSelected;
    private readonly HuntingLogClickGesture gesture = new();
    private nint currentAddon;
    private bool previousHeld, previousPressed, previousReleased;
    private volatile bool disposed;
    private bool reportedError;
    private bool inspected;
    private long nextScan;
    private int lastCount = -1;

    internal NativeHuntingLog(IFramework framework, IGameGui gameGui,
        Configuration config, Task<HuntingLogIndex?> indexTask, Action<HuntingLogTarget> onSelected)
    {
        this.framework = framework;
        this.gameGui = gameGui;
        this.config = config;
        this.onSelected = onSelected;
        this.indexTask = indexTask;
        framework.Update += OnUpdate;
    }

    private void Reset()
    {
        currentAddon = 0;
        previousHeld = previousPressed = previousReleased = false;
        inspected = false;
        lastCount = -1;
        nextScan = 0;
        gesture.Cancel();
        loadingReported = false;
    }

    private void OnUpdate(IFramework frameworkUpdate)
    {
        if (disposed) return;
        try
        {
            if (!config.EnableNativeHuntingLog) { Reset(); return; }
            var addon = gameGui.GetAddonByName<AtkUnitBase>(AddonName);
            if (addon == null || !addon->IsVisible || !addon->IsReady || addon->RootNode == null)
            { Reset(); return; }
            if (Index == null)
            {
                if (!loadingReported)
                {
                    loadingReported = true;
                    Plugin.ChatGui.Print($"[BeastieBuddy] {Loc.T(indexTask.IsCompleted ? "Hunting log data is unavailable." : "Hunting log data is still loading. Please wait a moment.")}");
                }
                return;
            }
            var input = UIInputData.Instance();
            if (input == null || !input->CursorInputs.IsGameWindowFocused)
            { Reset(); return; }

            var cursor = input->CursorInputs;
            var held = (cursor.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0;
            var pressed = (cursor.MouseButtonPressedFlags & MouseButtonFlags.LBUTTON) != 0;
            var released = (cursor.MouseButtonReleasedFlags & MouseButtonFlags.LBUTTON) != 0;
            if (currentAddon != (nint)addon)
            {
                Reset();
                currentAddon = (nint)addon;
                // Opening/closing the window or loading the plugin during a
                // held mouse button must never manufacture a click.
                previousHeld = held;
                previousPressed = pressed;
                previousReleased = released;
                Plugin.Log.Info("[HuntingLog] Original hunting log detected.");
                return;
            }

            var down = (pressed && !previousPressed) || (held && !previousHeld);
            var up = (released && !previousReleased) || (!held && previousHeld);
            previousHeld = held;
            previousPressed = pressed;
            previousReleased = released;

            // Sample live node identity at both click edges, not on every
            // frame, so scrolling and recycled list rows cannot select a
            // cached target. Occasional scans while open are diagnostic only.
            if (!inspected || Environment.TickCount64 >= nextScan)
            {
                inspected = true;
                nextScan = Environment.TickCount64 + 500;
                var count = 0;
                foreach (var address in CollectNodes(addon))
                    if (TryGetTarget((AtkResNode*)address, null, out _)) count++;
                if (count != lastCount)
                {
                    lastCount = count;
                    Plugin.Log.Info($"[HuntingLog] {count} visible monster name nodes detected.");
                }
            }

            gesture.Move(cursor.PositionX, cursor.PositionY);
            if (!down && !up) return;
            var hit = HitTest(addon, cursor.PositionX, cursor.PositionY, down ? "press" : "release");
            if (down)
                gesture.Begin(hit?.Key, cursor.PositionX, cursor.PositionY);
            if (up && gesture.End(hit?.Key, cursor.PositionX, cursor.PositionY) && hit != null)
            {
                var target = hit.Target;
                Plugin.Log.Info($"[HuntingLog] Selected '{target.DisplayName}' -> {string.Join(", ", target.EnglishNames)}.");
                onSelected(target);
            }
            else if (up && hit != null)
                Plugin.Log.Info($"[HuntingLog] Ignored release on '{hit.Target.DisplayName}' without a matching press.");
        }
        catch (Exception ex)
        {
            gesture.Cancel();
            if (!reportedError)
            {
                reportedError = true;
                Plugin.Log.Error(ex, "[HuntingLog] Could not process original hunting log mouse input.");
            }
        }
    }

    // Traverse actual ULD node lists (including list-item components), rather
    // than hard-coding hunting-log row IDs that can change after game updates.
    private static HashSet<nint> CollectNodes(AtkUnitBase* addon)
    {
        var nodes = new HashSet<nint>();
        void Visit(AtkUldManager* manager, int depth)
        {
            if (manager == null || manager->NodeList == null || depth > 16 || manager->NodeListCount > 4096) return;
            for (var i = 0; i < manager->NodeListCount && nodes.Count < 4096; i++)
            {
                var node = manager->NodeList[i];
                if (node == null || !nodes.Add((nint)node)) continue;
                if ((ushort)node->Type < 1000) continue;
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null) Visit(&component->UldManager, depth + 1);
            }
        }
        Visit(&addon->UldManager, 0);
        return nodes;
    }

    private static bool IsVisible(AtkResNode* node)
    {
        for (int i = 0; node != null && i < 64; i++, node = node->ParentNode)
            if (!node->IsVisible()) return false;
        return node == null;
    }

    private bool TryGetTarget(AtkResNode* node, IReadOnlySet<uint>? activeEntries, out HuntingLogTarget target)
    {
        target = null!;
        if (node == null || node->Type != NodeType.Text || !IsVisible(node)) return false;
        var text = ((AtkTextNode*)node)->NodeText.AsSpan();
        if (text.Length == 0 || text.Length > 512) return false;
        return Index is { } index && index.TryGet(new ReadOnlySeString(text).ExtractText(), out target, activeEntries);
    }

    private static bool ContainsPoint(AtkResNode* node, int x, int y)
    {
        Bounds bounds = default;
        node->GetBounds(&bounds);
        var left = Math.Min(bounds.Pos1.X, bounds.Pos2.X);
        var right = Math.Max(bounds.Pos1.X, bounds.Pos2.X);
        var top = Math.Min(bounds.Pos1.Y, bounds.Pos2.Y);
        var bottom = Math.Max(bounds.Pos1.Y, bounds.Pos2.Y);
        return right > left && bottom > top && x >= left && x < right && y >= top && y < bottom;
    }

    private static bool IsInsideList(AtkResNode* node, int x, int y)
    {
        var parent = node->ParentNode;
        for (int i = 0; parent != null && i < 64; i++, parent = parent->ParentNode)
        {
            if (parent->Type == NodeType.ClippingMask && !ContainsPoint(parent, x, y)) return false;
            if ((ushort)parent->Type < 1000) continue;
            var component = ((AtkComponentNode*)parent)->Component;
            if (component == null) continue;
            var type = component->GetComponentType();
            if ((type == ComponentType.List || type == ComponentType.TreeList) &&
                parent->Width > 0 && parent->Height > 0 && !ContainsPoint(parent, x, y)) return false;
        }
        return parent == null;
    }

    private sealed record Hit(HuntingLogClickKey Key, HuntingLogTarget Target);

    private Hit? HitTest(AtkUnitBase* addon, int x, int y, string phase)
    {
        if (x < 0 || y < 0 || x > short.MaxValue || y > short.MaxValue) return null;
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return null;
        // Ask the game's collision manager which native window is under the
        // actual cursor. This blocks clicks through other native windows,
        // outside the addon, or on scrolled/clipped-away entries.
        AddonCollision collision = default;
        stage->RaptureAtkUnitManager->AtkUnitManager.GetAddonCollision(&collision, (short)x, (short)y);
        if (collision.UnitBase != addon)
        {
            if (ContainsPoint(addon->RootNode, x, y))
                Plugin.Log.Info($"[HuntingLog] Mouse {phase} at ({x}, {y}) ignored: hunting log is not the topmost native window.");
            return null;
        }

        var agent = AgentMonsterNote.Instance();
        HashSet<uint>? entries = null;
        uint page = 0;
        if (agent != null && agent->BaseId != 0)
        {
            entries = new();
            for (var i = 0; i < 10; i++) entries.Add(agent->GetMonsterNoteIdForIndex(i));
            page = agent->GetMonsterNoteIdForIndex(0);
        }
        Hit? hit = null;
        foreach (var address in CollectNodes(addon))
        {
            var node = (AtkResNode*)address;
            if (node->Type != NodeType.Text || !IsVisible(node) || !ContainsPoint(node, x, y) ||
                !IsInsideList(node, x, y) || !TryGetTarget(node, entries, out var target)) continue;
            // Do not guess if two distinct visible names overlap.
            if (hit != null && !HuntingLogIndex.SameName(hit.Target.DisplayName, target.DisplayName)) return null;
            hit = new(new HuntingLogClickKey(address, target.DisplayName, page), target);
        }
        Plugin.Log.Info(hit == null
            ? $"[HuntingLog] Mouse {phase} at ({x}, {y}): no visible monster name."
            : $"[HuntingLog] Mouse {phase} at ({x}, {y}): '{hit.Target.DisplayName}'.");
        return hit;
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= OnUpdate;
        // We never write node flags or register native listeners, so no
        // game-owned pointers or event handles need cleaning up.
    }
}
