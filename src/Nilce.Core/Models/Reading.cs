namespace Nilce.Core.Models;

/// <summary>
/// A measured value, or the honest statement that it could not be measured.
/// NILCE never substitutes a default number for a missing sensor.
/// </summary>
public sealed record Reading<T>
{
    public bool IsAvailable { get; }
    public T Value { get; }
    public string? UnavailableReason { get; }

    private Reading(bool available, T value, string? reason)
    {
        IsAvailable = available;
        Value = value;
        UnavailableReason = reason;
    }

    public static Reading<T> Of(T value) => new(true, value, null);

    public static Reading<T> Unavailable(string reason) => new(false, default!, reason);

    public override string ToString() => IsAvailable ? $"{Value}" : $"Unavailable ({UnavailableReason})";
}
