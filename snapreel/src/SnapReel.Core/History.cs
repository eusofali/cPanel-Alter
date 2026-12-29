namespace SnapReel.Core;

/// <summary>Undo and redo over immutable states.</summary>
public sealed class History<T> where T : class
{
    private readonly List<T> _states;
    private readonly int _limit;
    private int _index;
    private T? _saved;

    public History(T initial, int limit = 100)
    {
        _states = [initial];
        _limit = limit;
    }

    public T Current => _states[_index];
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _states.Count - 1;

    /// <summary>True until the current state has been saved or copied.</summary>
    public bool IsDirty => !ReferenceEquals(Current, _saved);

    public void MarkSaved() => _saved = Current;

    public void Push(T state)
    {
        _states.RemoveRange(_index + 1, _states.Count - _index - 1);
        _states.Add(state);
        if (_states.Count > _limit + 1) _states.RemoveAt(0);
        _index = _states.Count - 1;
    }

    public void Undo() { if (CanUndo) _index--; }
    public void Redo() { if (CanRedo) _index++; }
}
