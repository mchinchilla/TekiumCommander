namespace Tekium.Commander.Abstractions.Prompts;

/// <summary>
/// The user said no, or there was no one to ask. Unlike <c>Cancelled</c> (the caller gave up), the module reports
/// the refusal, e.g. <c>Unavailable(HostKeyDeclined)</c>.
/// </summary>
public readonly record struct Declined;
