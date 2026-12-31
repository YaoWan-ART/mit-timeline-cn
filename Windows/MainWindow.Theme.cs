using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private static readonly Vector4 Ink = new(0.06f, 0.09f, 0.13f, 1);
    private static readonly Vector4 Surface = new(0.11f, 0.16f, 0.22f, 1);
    private static readonly Vector4 Selected = new(0.12f, 0.34f, 0.37f, 1);
    private static readonly Vector4 Blue = new(0.52f, 0.74f, 1f, 1);

    private readonly struct WindowTheme : IDisposable
    {
        private static readonly (ImGuiCol Key, Vector4 Color)[] Colors =
        {
            (ImGuiCol.ChildBg, Ink),
            (ImGuiCol.Text, new(0.91f, 0.94f, 0.99f, 1)),
            (ImGuiCol.TextDisabled, MutedColor),
            (ImGuiCol.PopupBg, Ink),
            (ImGuiCol.FrameBg, Surface),
            (ImGuiCol.FrameBgHovered, new(0.18f, 0.27f, 0.35f, 1)),
            (ImGuiCol.FrameBgActive, Selected),
            (ImGuiCol.Button, new(0.16f, 0.23f, 0.31f, 1)),
            (ImGuiCol.ButtonHovered, new(0.21f, 0.36f, 0.44f, 1)),
            (ImGuiCol.ButtonActive, Selected),
            (ImGuiCol.CheckMark, OkColor),
            (ImGuiCol.Header, Selected),
            (ImGuiCol.HeaderHovered, new(0.18f, 0.38f, 0.43f, 1)),
            (ImGuiCol.HeaderActive, Selected),
            (ImGuiCol.Separator, new(0.19f, 0.26f, 0.34f, 1)),
            (ImGuiCol.TableHeaderBg, Surface),
            (ImGuiCol.TableRowBg, Ink),
            (ImGuiCol.TableRowBgAlt, new(0.085f, 0.12f, 0.17f, 1)),
            (ImGuiCol.TableBorderLight, Surface),
            (ImGuiCol.TableBorderStrong, Surface),
        };

        public WindowTheme()
        {
            foreach (var (key, color) in Colors)
                ImGui.PushStyleColor(key, color);
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, Scaled(5));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Scaled(9), Scaled(5)));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Scaled(8), Scaled(7)));
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(Scaled(6), Scaled(4)));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Scaled(12), Scaled(10)));
        }

        public void Dispose()
        {
            ImGui.PopStyleVar(5);
            ImGui.PopStyleColor(Colors.Length);
        }
    }

    private static bool Primary(string text, bool enabled = true)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, OkColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.56f, 1, 0.89f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.33f, 0.76f, 0.7f, 1));
        ImGui.PushStyleColor(ImGuiCol.Text, Ink);
        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.Button(text);
        ImGui.EndDisabled();
        ImGui.PopStyleColor(4);
        return clicked;
    }

    private static void Segment(string text, int index, ref int value, float width)
    {
        var selected = value == index;
        ImGui.PushStyleColor(ImGuiCol.Button, selected ? Selected : Surface);
        ImGui.PushStyleColor(ImGuiCol.Text, selected ? OkColor : MutedColor);
        if (ImGui.Button(text, new Vector2(Scaled(width), 0)))
            value = index;
        ImGui.PopStyleColor(2);
    }

    private static float ListHeight() => Math.Max(Scaled(125), ImGui.GetContentRegionAvail().Y - Scaled(5));
}
