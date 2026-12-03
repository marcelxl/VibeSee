namespace VibeSee.Models;

public sealed record SlideshowOptions(
    int IntervalSeconds = 3,
    bool Loop = true,
    bool Shuffle = false,
    bool StartInFullscreen = true)
{
    public static SlideshowOptions Current { get; set; } = new();
}
