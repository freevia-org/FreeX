namespace FreeP.App.Compositor;

/// <summary>Identifies one native timer arm, even when the same slide is resumed.</summary>
public sealed class SlideShowAutoAdvanceArm
{
    public readonly record struct Token(long Generation, long DisplayVersion);

    private long _generation;
    private Token? _active;

    public Token Arm(long displayVersion)
    {
        var token = new Token(++_generation, displayVersion);
        _active = token;
        return token;
    }

    public void Stop() => _active = null;

    public bool TryConsume(Token token)
    {
        if (_active != token)
            return false;
        _active = null;
        return true;
    }
}
