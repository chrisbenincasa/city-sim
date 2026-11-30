using Borough.Core.Quantities;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Tests.Rules;

public sealed class TwoLevelWheelTests
{
    [Fact]
    public void DerivedSlotSet_supports_idempotent_add_remove_and_ordered_drain()
    {
        var set = new DerivedSlotSet();
        int[] prev = new int[16];
        int[] next = new int[16];
        int[] drained = new int[4];

        Assert.True(set.IsEmpty);
        Assert.True(set.Add(7, prev, next));
        Assert.False(set.Add(7, prev, next));
        Assert.True(set.Add(2, prev, next));
        Assert.True(set.Add(9, prev, next));
        Assert.True(set.Add(4, prev, next));
        Assert.True(set.IsUnsorted);
        Assert.Equal(4, set.Count);

        Assert.True(set.Contains(7, prev));
        Assert.True(set.Contains(2, prev));
        Assert.False(set.Contains(5, prev));

        Assert.True(set.Remove(7, prev, next));
        Assert.False(set.Remove(7, prev, next));
        Assert.False(set.Contains(7, prev));
        Assert.Equal(3, set.Count);

        int count = set.CopyOrdered(prev, next, ref drained);
        Assert.Equal(3, count);
        Assert.Equal([2, 4, 9], drained[..count]);
        Assert.False(set.IsUnsorted);

        Assert.Equal(2, set.PopFront(prev, next));
        Assert.Equal(2, set.Count);

        int drainedCount = set.DrainOrdered(prev, next, ref drained);
        Assert.Equal(2, drainedCount);
        Assert.Equal([4, 9], drained[..drainedCount]);
        Assert.True(set.IsEmpty);
        Assert.All(prev, v => Assert.Equal(0, v));
        Assert.All(next, v => Assert.Equal(0, v));
    }

    [Fact]
    public void DerivedSlotBitset_walks_and_drains_in_ascending_order_across_summary_blocks()
    {
        var bitset = new DerivedSlotBitset();
        int[] scratch = new int[4];

        Assert.True(bitset.IsEmpty);
        Assert.True(bitset.Add(10_000));
        Assert.False(bitset.Add(10_000));
        Assert.True(bitset.Add(5));
        Assert.True(bitset.Add(4096));
        Assert.True(bitset.Add(64));
        Assert.True(bitset.Add(0));
        Assert.Equal(5, bitset.Count);

        Assert.True(bitset.Remove(64));
        Assert.False(bitset.Remove(64));
        Assert.False(bitset.Contains(64));
        Assert.True(bitset.Contains(4096));
        Assert.Equal(4, bitset.Count);

        var walked = new List<int>();
        foreach (int slot in bitset.WalkOrdered()) { walked.Add(slot); }
        Assert.Equal([0, 5, 4096, 10_000], walked);

        int copied = bitset.CopyOrdered(ref scratch);
        Assert.Equal(4, copied);
        Assert.Equal([0, 5, 4096, 10_000], scratch[..copied]);

        int drained = bitset.DrainOrdered(ref scratch);
        Assert.Equal(4, drained);
        Assert.Equal([0, 5, 4096, 10_000], scratch[..drained]);
        Assert.True(bitset.IsEmpty);
    }

    [Fact]
    public void DerivedWheelBuckets_drains_in_ascending_slot_order_and_orders_dirty_only()
    {
        var buckets = new DerivedWheelBuckets(16);
        int[] next = new int[16];
        int[] scratch = new int[4];

        buckets.Append(3, 10, next);
        buckets.Append(3, 2, next);
        buckets.Append(3, 6, next);

        buckets.Append(5, 1, next);
        buckets.Append(5, 4, next);

        buckets.Order(next);

        Assert.Equal(2, buckets.PopFront(3, next));
        Assert.Equal(6, buckets.PopFront(3, next));
        Assert.Equal(10, buckets.PopFront(3, next));
        Assert.Equal(Rows.NoSlot, buckets.PopFront(3, next));

        buckets.Append(7, 9, next);
        buckets.Append(7, 3, next);
        buckets.Append(7, 5, next);

        int n = buckets.DrainBucket(7, next, ref scratch);
        Assert.Equal(3, n);
        Assert.Equal([3, 5, 9], scratch[..n]);
        Assert.True(buckets.IsEmpty(7));
    }

    [Fact]
    public void Derived_two_level_wheel_cascades_and_handles_multi_period_sleeps()
    {
        var wheel = new TwoLevelWheel<DerivedWheelBuckets>(
            new DerivedWheelBuckets(EventWheel.Size),
            new DerivedWheelBuckets(EventWheel.CoarseDays));

        Ticks[] due = new Ticks[8];
        int[] next = new int[8];
        int[] scratch = new int[8];

        // Day 0, Tick 100
        Ticks now = new(100);

        // Slot 3: due today at Tick 200 -> fine
        due[3] = new Ticks(200);
        wheel.ArmByDay(3, now, due[3], next);

        // Slot 1: due tomorrow at exact midnight (Tick 2048) -> coarse
        due[1] = new Ticks(Ticks.PerDay);
        wheel.ArmByDay(1, now, due[1], next);

        // Slot 5: due in 129 Days (beyond CoarseDays = 128) -> stays in coarse across Day 1 wrap
        due[5] = new Ticks((ulong)(EventWheel.CoarseDays + 1) * Ticks.PerDay + 50);
        wheel.ArmByDay(5, now, due[5], next);

        // Slot 2: due tomorrow at Tick 2048 -> coarse, same bucket as slot 1 (out of order)
        due[2] = new Ticks(Ticks.PerDay);
        wheel.ArmByDay(2, now, due[2], next);

        int n0 = wheel.DrainDue(new Ticks(200), next, ref scratch);
        Assert.Equal(1, n0);
        Assert.Equal(3, scratch[0]);

        // Advance to Day 1 midnight: cascade Day 1, leaving Day 129 in coarse bucket 1
        Ticks day1 = new(Ticks.PerDay);
        wheel.CascadeDue(day1, due, next);

        int n1 = wheel.DrainDue(day1, next, ref scratch);
        Assert.Equal(2, n1);
        Assert.Equal([1, 2], scratch[..n1]);

        // Slot 5 must NOT have cascaded on Day 1
        Assert.Equal(0, wheel.DrainDue(new Ticks(Ticks.PerDay + 50), next, ref scratch));
        Assert.False(wheel.Coarse.IsEmpty(wheel.CoarseBucketOf(day1)));

        // On Day 129 midnight, slot 5 cascades and drains at +50
        Ticks day129 = new((ulong)(EventWheel.CoarseDays + 1) * Ticks.PerDay);
        wheel.CascadeDue(day129, due, next);
        int n2 = wheel.DrainDue(new Ticks(day129.Raw + 50), next, ref scratch);
        Assert.Equal(1, n2);
        Assert.Equal(5, scratch[0]);
    }
}
