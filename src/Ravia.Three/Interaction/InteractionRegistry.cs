namespace Ravia.Three;

internal sealed class InteractionRegistry
{
    internal const int Limit = 1024;
    internal struct Registration
    {
        internal Object3D? Target;
        internal ComponentId Owner;
        internal PointerHandlers Handlers;
        internal long Epoch;
        internal bool Removed;
        internal double LastClick;
        internal Intersection Hit, Down;
        internal int Order, Next;
    }

    internal readonly Registration[] Slots = new Registration[Limit];
    internal readonly int[] Order = new int[Limit];
    internal int Count, Length;
    internal bool Overflow;
    private long _generation;
    private int _ordinal;
    // Object IDs are immutable. Index plus one leaves zero as the empty link.
    private readonly int[] _heads = new int[2 * Limit];

    internal void Erase(int index)
    {
        ref int link = ref _heads[Slots[index].Target!.Id & (_heads.Length - 1)];
        while (link != index + 1) link = ref Slots[link - 1].Next;
        link = Slots[index].Next;
        Slots[index] = default;
        Count--;
    }

    internal int Add(Object3D target, ComponentId owner, PointerHandlers handlers)
    {
        for (int i = 0; i < Limit; i++)
        {
            if (Slots[i].Target != null) continue;
            Slots[i] = new Registration { Target = target, Owner = owner, Handlers = handlers, Epoch = ++_generation, LastClick = -1 };
            Count++;
            ref int link = ref _heads[target.Id & (_heads.Length - 1)];
            while (link != 0 && link <= i) link = ref Slots[link - 1].Next;
            Slots[i].Next = link;
            link = i + 1;
            return i;
        }
        throw new InvalidOperationException("Canvas interaction registration limit exceeded.");
    }

    internal void Begin()
    {
        for (int i = 0; i < Length; i++) Slots[Order[i]].Hit = default;
        Length = _ordinal = 0;
        Overflow = false;
    }

    internal void Offer(in Intersection hit, Object3D? captured = null)
    {
        int ancestors = 0;
        for (Object3D? obj = captured ?? hit.Object; obj != null; obj = obj.Parent)
        {
            for (int i = _heads[obj.Id & (_heads.Length - 1)] - 1; i >= 0; i = Slots[i].Next - 1)
            {
                ref var slot = ref Slots[i];
                if (slot.Removed || slot.Target != obj) continue;
                if (obj != (captured ?? hit.Object) && ++ancestors > 64) { Overflow = true; return; }
                if (slot.Hit.Object == null) Order[Length++] = i;
                else if (captured != null || slot.Hit.Distance <= hit.Distance) continue;
                slot.Hit = hit;
                slot.Order = _ordinal++;
            }
        }
    }

    internal void Sort()
    {
        for (int i = 1; i < Length; i++)
        {
            int index = Order[i], j = i;
            ref var next = ref Slots[index];
            while (j > 0)
            {
                ref var prev = ref Slots[Order[j - 1]];
                if (prev.Hit.Distance < next.Hit.Distance || (prev.Hit.Distance == next.Hit.Distance && prev.Order < next.Order)) break;
                Order[j] = Order[j - 1];
                j--;
            }
            Order[j] = index;
        }
    }
}
