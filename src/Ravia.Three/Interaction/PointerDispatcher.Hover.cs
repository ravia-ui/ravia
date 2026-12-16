using static Ravia.Three.PointerAction;

namespace Ravia.Three;

internal sealed partial class PointerDispatcher
{
    private readonly record struct Hover(int Index, Intersection Hit);

    private int _block = -1;
    private bool _overStop;

    private int Boundary(int direct)
    {
        if (_block >= 0)
        {
            for (int i = 0; i < direct; i++)
                if (Registry.Order[i] == _block) return i + 1;
            _block = -1;
        }
        return direct;
    }

    private void Reconcile(int direct)
    {
        for (int i = _hoverCount - 1; i >= 0; i--)
        {
            int j = 0;
            while (j < direct && Registry.Order[j] != _hover[i].Index) j++;
            if (j == direct) Exit(i);
        }
        for (int i = 0; i < direct && !_cancel; i++)
        {
            int index = Registry.Order[i];
            ref var slot = ref Registry.Slots[index];
            int j = i;
            while (j < _hoverCount && _hover[j].Index != index) j++;
            bool entering = j == _hoverCount;
            if (entering) _hoverCount++;
            _hover[j] = _hover[i];
            _hover[i] = new(index, slot.Hit);
            if (!entering) continue;
            Invoke(index, PointerOver, slot.Hit, true);
            Invoke(index, PointerEnter, slot.Hit, true);
            if (_stopped)
            {
                _stopped = false;
                _block = index;
                _overStop = true;
                Trim(i + 1);
                return;
            }
        }
    }

    private void Trim(int keep)
    {
        while (_hoverCount > keep) Exit(_hoverCount - 1);
    }

    private void FlushHover() => Trim(0);

    private void Exit(int i)
    {
        var old = _hover[i];
        if (_block == old.Index) _block = -1;
        Array.Copy(_hover, i + 1, _hover, i, --_hoverCount - i);
        _hover[_hoverCount] = default;
        bool stopped = _stopped;
        Exception? first = null;
        try { Invoke(old.Index, PointerOut, old.Hit, false); }
        catch (Exception ex) { first = ex; }
        try { Invoke(old.Index, PointerLeave, old.Hit, false); }
        catch (Exception ex) { first ??= ex; }
        _stopped = stopped;
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
    }
}
