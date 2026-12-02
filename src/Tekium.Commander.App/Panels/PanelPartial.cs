namespace Tekium.Commander.App.Panels;

/// <summary>Some entries were read before an error; they are shown.</summary>
internal readonly record struct PanelPartial(int NativeErrorCode);
