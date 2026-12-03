namespace Ravia.Controls;

/// <summary>
/// Zero-reflection, NativeAOT-safe observable form validation and dirty-state store cascaded by
/// <see cref="Form"/> and observed by <see cref="ValidationMessage"/> (0 B steady-state GC).
/// </summary>
/// <remarks>
/// Uses explicit C# validation delegates instead of reflection-based <c>DataAnnotations</c> so unused
/// validation paths trim cleanly under NativeAOT. <see cref="IsDirty"/> is designed to integrate
/// directly with route leave guards (<c>ICanDeactivate</c>).
/// </remarks>
public sealed class FormContext : RaviaObservable
{
    private struct FieldSlot
    {
        public string FieldName;
        public string? ErrorMessage;
        public Func<string?>? Validator;
        public bool IsTouched;
        public bool IsDirty;
    }

    private FieldSlot[] _slots = new FieldSlot[8];
    private int _count;
    private Action<FormContext>? _formValidator;
    private RaviaCallback _onValidSubmit;
    private RaviaCallback _onInvalidSubmit;
    private bool _isSubmitted;
    private bool _suppressNotifications;
    private uint _validationVersion;

    /// <summary>Monotonic validation state version incremented whenever errors, dirty, touched, or submitted state changes.</summary>
    public uint ValidationVersion => _validationVersion;

    /// <summary>True when at least one field currently carries an error message.</summary>
    public bool HasErrors => ErrorCount > 0;

    /// <summary>True when no fields currently carry an error message.</summary>
    public bool IsValid => ErrorCount == 0;

    /// <summary>Number of fields currently carrying a non-empty validation error.</summary>
    public int ErrorCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _count; i++)
            {
                if (!string.IsNullOrEmpty(_slots[i].ErrorMessage))
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>True when any field has been marked dirty via <see cref="MarkDirty"/> since mount or the last <see cref="Reset"/>.</summary>
    public bool IsDirty
    {
        get
        {
            for (int i = 0; i < _count; i++)
            {
                if (_slots[i].IsDirty)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>True after <see cref="TryValidate"/> or <see cref="RequestSubmit"/> has run until <see cref="Reset"/> is called.</summary>
    public bool IsSubmitted => _isSubmitted;

    /// <summary>Registers an explicit form-level validation callback invoked by <see cref="TryValidate"/>.</summary>
    public void SetValidator(Action<FormContext>? validator) => _formValidator = validator;

    /// <summary>Registers or removes a per-field validation callback for <paramref name="field"/>.</summary>
    public void SetFieldValidator(string field, Func<string?>? validator)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        int idx = FindOrAllocate(field);
        _slots[idx].Validator = validator;
    }

    /// <summary>Assigns or clears the validation error message for <paramref name="field"/>.</summary>
    public void SetError(string field, string? message)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        string? normalized = string.IsNullOrEmpty(message) ? null : message;
        int idx = FindOrAllocate(field);
        if (string.Equals(_slots[idx].ErrorMessage, normalized, StringComparison.Ordinal))
        {
            return;
        }

        _slots[idx].ErrorMessage = normalized;
        BumpAndNotify();
    }

    /// <summary>Clears any validation error for <paramref name="field"/>.</summary>
    public void ClearError(string field)
    {
        if (string.IsNullOrEmpty(field))
        {
            return;
        }

        int idx = FindSlot(field);
        if (idx >= 0 && _slots[idx].ErrorMessage is not null)
        {
            _slots[idx].ErrorMessage = null;
            BumpAndNotify();
        }
    }

    /// <summary>Clears all validation error messages without resetting dirty or touched flags.</summary>
    public void ClearErrors()
    {
        bool changed = false;
        for (int i = 0; i < _count; i++)
        {
            if (_slots[i].ErrorMessage is not null)
            {
                _slots[i].ErrorMessage = null;
                changed = true;
            }
        }

        if (changed)
        {
            BumpAndNotify();
        }
    }

    /// <summary>Gets the current validation error message for <paramref name="field"/>, or <c>null</c> when valid (0 B GC).</summary>
    public string? GetError(string field)
    {
        if (string.IsNullOrEmpty(field))
        {
            return null;
        }

        int idx = FindSlot(field);
        return idx >= 0 ? _slots[idx].ErrorMessage : null;
    }

    /// <summary>True when <paramref name="field"/> currently carries a non-empty validation error (0 B GC).</summary>
    public bool HasError(string field) => !string.IsNullOrEmpty(GetError(field));

    /// <summary>Marks <paramref name="field"/> as modified by user input.</summary>
    public void MarkDirty(string field)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        int idx = FindOrAllocate(field);
        if (!_slots[idx].IsDirty)
        {
            _slots[idx].IsDirty = true;
            BumpAndNotify();
        }
    }

    /// <summary>Marks <paramref name="field"/> as touched (visited/blurred by user).</summary>
    public void MarkTouched(string field)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        int idx = FindOrAllocate(field);
        if (!_slots[idx].IsTouched)
        {
            _slots[idx].IsTouched = true;
            BumpAndNotify();
        }
    }

    /// <summary>Returns <c>true</c> when <paramref name="field"/> has been marked touched (0 B GC).</summary>
    public bool IsTouched(string field)
    {
        if (string.IsNullOrEmpty(field))
        {
            return false;
        }

        int idx = FindSlot(field);
        return idx >= 0 && _slots[idx].IsTouched;
    }

    /// <summary>
    /// Clears prior validation errors in place, executes all per-field validators and the form-level
    /// validator, marks <see cref="IsSubmitted"/> as <c>true</c>, and raises a single batched change
    /// notification (0 B GC once field slots are warmed up).
    /// </summary>
    public bool TryValidate()
    {
        bool prevSuppress = _suppressNotifications;
        _suppressNotifications = true;
        try
        {
            for (int i = 0; i < _count; i++)
            {
                _slots[i].ErrorMessage = null;
            }

            for (int i = 0; i < _count; i++)
            {
                Func<string?>? fieldValidator = _slots[i].Validator;
                if (fieldValidator is not null)
                {
                    string? err = fieldValidator();
                    if (!string.IsNullOrEmpty(err))
                    {
                        _slots[i].ErrorMessage = err;
                    }
                }
            }

            _formValidator?.Invoke(this);
            _isSubmitted = true;
        }
        finally
        {
            _suppressNotifications = prevSuppress;
        }

        BumpAndNotify();
        return IsValid;
    }

    /// <summary>
    /// Validates a single <paramref name="field"/> using its registered field validator, marks it touched,
    /// and notifies observers if its error or touched state changed.
    /// </summary>
    public bool TryValidateField(string field)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        int idx = FindOrAllocate(field);
        bool changed = !_slots[idx].IsTouched;
        _slots[idx].IsTouched = true;

        if (_slots[idx].Validator is { } validator)
        {
            string? next = validator();
            string? normalized = string.IsNullOrEmpty(next) ? null : next;
            if (!string.Equals(_slots[idx].ErrorMessage, normalized, StringComparison.Ordinal))
            {
                _slots[idx].ErrorMessage = normalized;
                changed = true;
            }
        }

        if (changed)
        {
            BumpAndNotify();
        }

        return string.IsNullOrEmpty(_slots[idx].ErrorMessage);
    }

    /// <summary>
    /// Runs <see cref="TryValidate"/> and invokes the attached <see cref="Form.OnValidSubmit"/> or
    /// <see cref="Form.OnInvalidSubmit"/> callback with 0 B GC.
    /// </summary>
    public void RequestSubmit()
    {
        if (TryValidate())
        {
            _onValidSubmit.Invoke();
        }
        else
        {
            _onInvalidSubmit.Invoke();
        }
    }

    /// <summary>
    /// Clears all validation errors, dirty flags, touched flags, and <see cref="IsSubmitted"/> state.
    /// Does not mutate caller-owned component fields or ViewModel properties.
    /// </summary>
    public void Reset()
    {
        bool changed = _isSubmitted;
        _isSubmitted = false;
        for (int i = 0; i < _count; i++)
        {
            if (_slots[i].ErrorMessage is not null || _slots[i].IsDirty || _slots[i].IsTouched)
            {
                _slots[i].ErrorMessage = null;
                _slots[i].IsDirty = false;
                _slots[i].IsTouched = false;
                changed = true;
            }
        }

        if (changed)
        {
            BumpAndNotify();
        }
    }

    internal void AttachSubmitCallbacks(RaviaCallback onValid, RaviaCallback onInvalid)
    {
        _onValidSubmit = onValid;
        _onInvalidSubmit = onInvalid;
    }

    internal void DetachSubmitCallbacks()
    {
        _onValidSubmit = RaviaCallback.None;
        _onInvalidSubmit = RaviaCallback.None;
    }

    private void BumpAndNotify()
    {
        if (_suppressNotifications)
        {
            return;
        }

        unchecked
        {
            _validationVersion++;
        }

        NotifyChanged();
    }

    private int FindSlot(string field)
    {
        for (int i = 0; i < _count; i++)
        {
            if (string.Equals(_slots[i].FieldName, field, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private int FindOrAllocate(string field)
    {
        int existing = FindSlot(field);
        if (existing >= 0)
        {
            return existing;
        }

        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        int idx = _count++;
        _slots[idx] = new FieldSlot { FieldName = field };
        return idx;
    }
}
