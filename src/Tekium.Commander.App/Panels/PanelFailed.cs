namespace Tekium.Commander.App.Panels;

/// <summary>Any other OS error.</summary>
internal readonly record struct PanelFailed(int NativeErrorCode);
