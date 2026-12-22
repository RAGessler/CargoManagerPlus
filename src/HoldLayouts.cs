using System;
using System.Collections.Generic;
using UnityEngine;

// One way the game can pack the load. A slot is a unit's place in a list sorted by type and then
// from the tail forward, so slots match up between layouts of the same units.
internal sealed class HoldLayout
{
    internal string Load;   // the order to load the units in, one character per unit
    internal int[] Slots;   // slot of each unit, by load order
    internal Rect[] Places; // where the unit in each slot sits, in metres from the hold's rear left corner
    internal int[] Turns;   // when the unit in each slot drops, from 0
}

// Finds the ways the units in the hold can be arranged.
// The game packs units in the order they were loaded, and always drops the one whose centre is
// nearest the tail. The host packs the list it is sent the same way, so the only thing to choose
// is the order of that list, and only the layouts that some order gives are possible.
internal sealed class HoldLayouts
{
    // Trying every order is only practical for small loads. Past this, look at orders close to
    // the current one and at random ones.
    private const int MostOrders = 5040;
    private const int MostInserts = 15000;

    // How much moving the other units counts against a layout, next to missing the wanted spot.
    private const float Disturbance = 0.25f;
    // Where a unit sits along the hold decides when it drops. Which side it is on matters less.
    private const float Sideways = 0.5f;

    // How far past the end of the load counts as past it, in metres, and what each turn then costs:
    // more than any distance can.
    private const float Past = 0.5f, PerTurn = 1000f;

    private readonly Vector2[] sizes; // width and length of each type
    private readonly Vector2 hold;
    private readonly RectPacker packer;
    private readonly List<HoldLayout> found = new List<HoldLayout>();
    private readonly HashSet<string> tried = new HashSet<string>();
    private char[] sorted; // the type in each slot
    private int inserts;

    internal HoldLayout Now { get { return found[0]; } }
    internal IList<HoldLayout> Found { get { return found; } }
    internal bool Complete { get; private set; } // whether every order was tried

    // Load has one character per unit, starting at 'A' for the first type. It must fit.
    internal HoldLayouts(Vector2[] sizes, float holdWidth, float holdLength, string load)
    {
        this.sizes = sizes;
        hold = new Vector2(holdWidth, holdLength);
        packer = new RectPacker(holdWidth, holdLength);
        Try(load);
        if (found.Count == 0) throw new ArgumentException("the load does not fit");
        Search(load);
    }

    // The order the game drops placed units in, as indexes into the list.
    internal static int[] Drops(IReadOnlyList<Rect> placed, float holdLength)
    {
        // The same sums the game does, so units that sit level compare as they do there.
        float front = 0f;
        for (int i = 0; i < placed.Count; i++) front = Mathf.Max(front, placed[i].yMax);
        float offset = holdLength * 0.5f - front * 0.5f;
        float[] z = new float[placed.Count];
        int[] order = new int[placed.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
            z[i] = placed[i].center.y - holdLength * 0.5f;
            z[i] += offset;
        }
        // Of units that are level, the one loaded first goes first.
        Array.Sort(order, (a, b) => z[a] != z[b] ? z[a].CompareTo(z[b]) : a.CompareTo(b));
        return order;
    }

    // The layout that puts the unit in this slot nearest the wanted spot without moving the
    // others more than it has to. At is the slot the unit gets in it.
    // Past either end of the load means to drop as early, or as late, as it can.
    internal HoldLayout Nearest(int slot, Vector2 wanted, out int at)
    {
        HoldLayout best = null;
        float least = float.MaxValue;
        at = slot;
        int end = PastEnd(slot, wanted);
        char type = sorted[slot];
        foreach (HoldLayout layout in found)
            for (int to = 0; to < layout.Places.Length; to++)
            {
                if (sorted[to] != type) continue;
                Vector2 miss = layout.Places[to].center - wanted;
                miss.x *= Sideways;
                float cost = miss.magnitude;
                if (end < 0) cost += PerTurn * layout.Turns[to];
                if (end > 0) cost += PerTurn * (layout.Turns.Length - 1 - layout.Turns[to]);
                if (cost >= least) continue;
                float moved = 0f;
                for (int i = 0; i < layout.Places.Length; i++)
                    if (i != slot) moved += (layout.Places[NewSlot(i, slot, to)].center - Now.Places[i].center).magnitude;
                cost += Disturbance * moved / Mathf.Max(1, layout.Places.Length - 1);
                if (cost >= least) continue;
                least = cost;
                best = layout;
                at = to;
            }
        return best;
    }

    // Every turn the unit in this slot, or another of its type, can drop at.
    internal List<int> TurnsFor(int slot)
    {
        SortedSet<int> turns = new SortedSet<int>();
        foreach (HoldLayout layout in found)
            for (int i = 0; i < sorted.Length; i++)
                if (sorted[i] == sorted[slot]) turns.Add(layout.Turns[i]);
        return new List<int>(turns);
    }

    // -1 if the unit would stick out of the load at the tail, 1 at the nose, 0 if neither.
    internal int PastEnd(int slot, Vector2 wanted)
    {
        float tail = float.MaxValue, nose = 0f, half = Now.Places[slot].height * 0.5f;
        foreach (Rect place in Now.Places)
        {
            tail = Mathf.Min(tail, place.yMin);
            nose = Mathf.Max(nose, place.yMax);
        }
        return wanted.y - half < tail - Past ? -1 : wanted.y + half > nose + Past ? 1 : 0;
    }

    // The slot a unit gets when the unit in slot from goes to slot to, which is of the same type.
    // The rest of that type keep their order among themselves.
    internal static int NewSlot(int slot, int from, int to)
    {
        if (slot == from) return to;
        if (slot > from) slot--;
        return slot >= to ? slot + 1 : slot;
    }

    private void Search(string load)
    {
        if (CountOrders(load) <= MostOrders)
        {
            char[] order = load.ToCharArray();
            Array.Sort(order);
            do Try(new string(order)); while (NextOrder(order));
            Complete = true;
            return;
        }
        // Every single unit moved to every other place, and every two units swapped.
        for (int from = 0; from < load.Length; from++)
            for (int to = 0; to < load.Length && inserts < MostInserts; to++)
            {
                Try(load.Remove(from, 1).Insert(to, load.Substring(from, 1)));
                char[] swap = load.ToCharArray();
                swap[from] = load[to];
                swap[to] = load[from];
                Try(new string(swap));
            }
        System.Random random = new System.Random(1);
        char[] mixed = load.ToCharArray();
        for (int round = 0; round < MostInserts && inserts < MostInserts; round++)
        {
            for (int i = mixed.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                char c = mixed[i]; mixed[i] = mixed[j]; mixed[j] = c;
            }
            Try(new string(mixed));
        }
    }

    private void Try(string load)
    {
        if (!tried.Add(load)) return;
        packer.Reset();
        int n = load.Length;
        Rect[] placed = new Rect[n];
        Vector2 far = Vector2.zero;
        for (int i = 0; i < n; i++)
        {
            Vector2 size = sizes[load[i] - 'A'];
            inserts++;
            Rect? at = packer.Insert(size.x, size.y);
            if (!at.HasValue) return;
            placed[i] = at.Value;
            far = Vector2.Max(far, placed[i].max);
        }

        int[] bySlot = new int[n];
        for (int i = 0; i < n; i++) bySlot[i] = i;
        Array.Sort(bySlot, (a, b) =>
        {
            if (load[a] != load[b]) return load[a].CompareTo(load[b]);
            if (placed[a].y != placed[b].y) return placed[a].y.CompareTo(placed[b].y);
            return placed[a].x != placed[b].x ? placed[a].x.CompareTo(placed[b].x) : a.CompareTo(b);
        });
        HoldLayout layout = new HoldLayout();
        layout.Load = load;
        layout.Slots = new int[n];
        layout.Places = new Rect[n];
        layout.Turns = new int[n];
        // The game centres the whole load in the hold.
        Vector2 offset = (hold - far) * 0.5f;
        for (int slot = 0; slot < n; slot++)
        {
            Rect place = placed[bySlot[slot]];
            layout.Slots[bySlot[slot]] = slot;
            layout.Places[slot] = new Rect(place.position + offset, place.size);
        }
        int[] drops = Drops(placed, hold.y);
        for (int turn = 0; turn < n; turn++) layout.Turns[layout.Slots[drops[turn]]] = turn;
        if (sorted == null)
        {
            sorted = load.ToCharArray();
            Array.Sort(sorted);
        }
        found.Add(layout);
    }

    // How many different orders there are, treating units of one type as the same.
    private static double CountOrders(string load)
    {
        double count = 1;
        Dictionary<char, int> seen = new Dictionary<char, int>();
        for (int i = 0; i < load.Length; i++)
        {
            int n;
            seen.TryGetValue(load[i], out n);
            seen[load[i]] = ++n;
            count = count * (i + 1) / n;
        }
        return count;
    }

    // Steps a sorted array through every different order.
    private static bool NextOrder(char[] a)
    {
        int i = a.Length - 2;
        while (i >= 0 && a[i] >= a[i + 1]) i--;
        if (i < 0) return false;
        int j = a.Length - 1;
        while (a[j] <= a[i]) j--;
        char c = a[i]; a[i] = a[j]; a[j] = c;
        Array.Reverse(a, i + 1, a.Length - i - 1);
        return true;
    }
}
