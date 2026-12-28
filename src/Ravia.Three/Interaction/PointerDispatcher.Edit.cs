namespace Ravia.Three;

/// <summary>
/// Editors before meshes (plan m10d F3b-3 E2-E4). A handle takes the press at once. A draggable object is only a candidate
/// until the pointer passed the slop, so that a tap still reaches the mesh.
/// </summary>
internal sealed partial class PointerDispatcher
{
    private EditControl? _edit;
    private bool _editing, _refused;

    /// <summary>Whether an edit or a drag candidate owns the current press.</summary>
    internal bool HoldsEdit => _edit != null;

    internal bool Holds(EditControl editor) => ReferenceEquals(_edit, editor);

    /// <summary>Offers the event to the editors. True when neither the meshes nor the camera may see it.</summary>
    private bool RouteEdit(ViewAction kind)
    {
        if (_editing || _refused)
        {
            _stopped = true;
            if (kind == ViewAction.Move) _edit?.Move(Pointer);
            else if (kind == ViewAction.Up) EndEdit(cancelled: false);
            return true;
        }

        if (_edit != null)
        {
            if (kind == ViewAction.Up) EndEdit(cancelled: false);
            if (kind != ViewAction.Move || !_dragged) return false;
            StartDrag();
            return true;
        }

        if (kind == ViewAction.Down) return !_input.Secondary && !_state.IsPointerLocked && PressEditor();
        if (kind is not (ViewAction.Move or ViewAction.Refresh) || _pressed || _input.Touch || !HoverEditors(!_input.Outside)) return false;
        FlushHover();
        return true;
    }

    private EditPointer Pointer => new(
        new Vector2((2 * _input.X / _input.Width) - 1, 1 - (2 * _input.Y / _input.Height)), _input.Modifiers, _input.Touch);

    private bool PressEditor()
    {
        EditPointer at = Pointer;
        if ((_edit = Find(handles: true, at)) == null)
        {
            _edit = Find(handles: false, at);
            return false;
        }

        Claim();
        FlushHover();
        if (!_cancel) BeginEdit();
        return true;
    }

    /// <summary>The last mounted editor of a kind that has something under the pointer.</summary>
    private EditControl? Find(bool handles, in EditPointer at)
    {
        List<EditControl> editors = _state.Editors;
        for (int i = editors.Count - 1; i >= 0; i--)
        {
            EditControl editor = editors[i];
            if (editor.Handles == handles && editor.Active && editor.Press(at)) return editor;
        }

        return null;
    }

    private void StartDrag()
    {
        Claim();
        FlushHover();
        for (int i = 0; i < Registry.Slots.Length; i++) Terminate(i);
        if (_cancel) return;
        BeginEdit();
        if (!_cancel) _edit?.Move(Pointer);
    }

    /// <summary>
    /// Before any callback: a mesh that hears of the end of its press cannot capture the pointer again, and whatever
    /// <c>OnStart</c> does or throws ends the edit.
    /// </summary>
    private void Claim() => _claimed = _stopped = _editing = true;

    /// <summary>A refused edit still keeps the press: the pointer is on a handle, so neither the camera nor a mesh is meant.</summary>
    private void BeginEdit()
    {
        _state.Control?.Cancel();
        if (_edit!.Begin()) return;
        _refused = true;
        EndEdit(cancelled: false);
    }

    private void EndEdit(bool cancelled)
    {
        EditControl? edit = _edit;
        _edit = null;
        _editing = false;

        // Nothing hovers after a finger, or outside the view.
        if (_input.Touch || _input.Outside) HoverEditors(false);
        _state.EndHold();
        edit?.End(cancelled);
    }

    /// <summary>Highlights the topmost handle under the pointer and clears the others.</summary>
    private bool HoverEditors(bool inside)
    {
        List<EditControl> editors = _state.Editors;
        if (editors.Count == 0) return false;
        EditPointer at = Pointer;
        bool over = false;
        for (int i = editors.Count - 1; i >= 0; i--) over |= editors[i].Hover(at, inside && !over && editors[i].Active);
        return over;
    }
}
