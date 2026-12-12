using Borough.Core.Entities;
using Borough.Core.Rules;
using Borough.Core.Tables;

namespace Borough.Core.Space;

/// <summary>
/// Derived index over <see cref="ServiceAllowanceTable"/>: constant-time lookup by
/// <c>(Business, ResourceId)</c> and an ascending-slot-ordered intrusive list per service
/// <see cref="ResourceId"/>.
/// </summary>
/// <remarks>
/// <para>
/// Replaces full-table scans in <see cref="World.FindAllowance"/>,
/// <see cref="World.CloseAllowances"/>, and <c>RuleEngine</c> office provider selection.
/// </para>
/// <para>
/// Each per-service list is kept in ascending allowance-row slot order so provider tie-breaks over
/// <see cref="Determinism.PurposeTag.ProviderChoice"/> visit candidates in the exact same order as
/// a slot-order table scan, both during live runs and after <see cref="Rebuild"/>.
/// </para>
/// <para>
/// Must be refreshed serially via <see cref="Ensure"/> before <see cref="TickPhase.Decide"/> opens;
/// triggering a lazy rebuild during Phase 2 throws to preserve <c>adr/0037</c>'s read-only contract.
/// </para>
/// </remarks>
public sealed class ServiceAllowanceIndex
{
    // Slot-plus-one encoded throughout so a zero-filled array represents empty lists / no link.
    private int[] _businessHead = [];
    private int[] _businessNext = [];

    private int[] _serviceHead = [];
    private int[] _serviceTail = [];
    private int[] _servicePrev = [];
    private int[] _serviceNext = [];

    private bool _stale = true;

    /// <summary>Marks the index out of date; the next <see cref="Ensure"/> rebuilds it.</summary>
    public void Invalidate() => _stale = true;

    /// <summary>
    /// Ensures the index is fresh. Throws if stale during <see cref="TickPhase.Decide"/> so lazy
    /// mutation cannot silently escape <see cref="Simulation.VerifyDecideWritesNothing"/> or race
    /// across parallel Decide workers.
    /// </summary>
    public void Ensure(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (!_stale)
        {
            return;
        }

        if (world.InDecide)
        {
            throw new InvalidOperationException(
                "ServiceAllowanceIndex is stale during TickPhase.Decide. Call "
                + "ServiceAllowanceIndex.Ensure(world) serially before Phase 2 opens so Decide "
                + "remains read-only and thread-safe (adr/0037).");
        }

        Rebuild(world);
    }

    /// <summary>Rebuilds both indices from live <see cref="ServiceAllowanceTable"/> rows.</summary>
    public void Rebuild(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        int businesses = world.Businesses.Rows.SlotCount;
        int services = world.Rules.ResourceCount + 1;
        int rows = world.ServiceAllowances.Rows.SlotCount;

        EnsureArray(ref _businessHead, businesses);
        EnsureArray(ref _serviceHead, services);
        EnsureArray(ref _serviceTail, services);
        EnsureArray(ref _businessNext, rows);
        EnsureArray(ref _servicePrev, rows);
        EnsureArray(ref _serviceNext, rows);

        Array.Clear(_businessHead);
        Array.Clear(_serviceHead);
        Array.Clear(_serviceTail);
        Array.Clear(_businessNext);
        Array.Clear(_servicePrev);
        Array.Clear(_serviceNext);

        ServiceAllowanceTable allowances = world.ServiceAllowances;

        // Ascending slot order guarantees every per-service list is already sorted by row slot.
        for (int row = 0; row < rows; row++)
        {
            if (!allowances.Rows.IsLive(row)
                || !world.Businesses.Rows.TryResolve(allowances.Provider[row], out int provider))
            {
                continue;
            }

            int serviceId = allowances.Service[row].Raw;

            if (serviceId <= 0 || serviceId >= _serviceHead.Length)
            {
                continue;
            }

            LinkBusiness(row, provider);
            AppendService(row, serviceId);
        }

        _stale = false;
    }

    /// <summary>
    /// Finds the allowance row for <paramref name="providerSlot"/> making
    /// <paramref name="service"/>, or <see cref="Rows.NoSlot"/>.
    /// </summary>
    public int Find(World world, int providerSlot, ResourceId service)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        if (providerSlot < 0 || providerSlot >= _businessHead.Length)
        {
            return Rows.NoSlot;
        }

        int encoded = _businessHead[providerSlot];

        while (encoded != 0)
        {
            int row = encoded - 1;

            if (world.ServiceAllowances.Service[row] == service)
            {
                return row;
            }

            encoded = _businessNext[row];
        }

        return Rows.NoSlot;
    }

    /// <summary>First allowance row for <paramref name="service"/> in ascending slot order, or <see cref="Rows.NoSlot"/>.</summary>
    public int FirstForService(World world, ResourceId service)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        int id = service.Raw;

        return id > 0 && id < _serviceHead.Length ? _serviceHead[id] - 1 : Rows.NoSlot;
    }

    /// <summary>Next allowance row in the same service list, or <see cref="Rows.NoSlot"/>.</summary>
    public int NextForService(int allowanceRow) =>
        allowanceRow >= 0 && allowanceRow < _serviceNext.Length
            ? _serviceNext[allowanceRow] - 1
            : Rows.NoSlot;

    /// <summary>First allowance row owned by <paramref name="providerSlot"/>, or <see cref="Rows.NoSlot"/>.</summary>
    public int FirstForBusiness(World world, int providerSlot)
    {
        ArgumentNullException.ThrowIfNull(world);

        Ensure(world);

        return providerSlot >= 0 && providerSlot < _businessHead.Length
            ? _businessHead[providerSlot] - 1
            : Rows.NoSlot;
    }

    /// <summary>Next allowance row owned by the same Business, or <see cref="Rows.NoSlot"/>.</summary>
    public int NextForBusiness(int allowanceRow) =>
        allowanceRow >= 0 && allowanceRow < _businessNext.Length
            ? _businessNext[allowanceRow] - 1
            : Rows.NoSlot;

    /// <summary>Records a newly allocated allowance row while keeping ascending service-list order.</summary>
    internal void Add(World world, int allowanceRow, int providerSlot, ResourceId service)
    {
        if (_stale)
        {
            return;
        }

        int serviceId = service.Raw;

        if (serviceId <= 0)
        {
            return;
        }

        EnsureGrow(ref _businessHead, providerSlot + 1);
        EnsureGrow(ref _serviceHead, serviceId + 1);
        EnsureGrow(ref _serviceTail, serviceId + 1);
        EnsureGrow(ref _businessNext, allowanceRow + 1);
        EnsureGrow(ref _servicePrev, allowanceRow + 1);
        EnsureGrow(ref _serviceNext, allowanceRow + 1);

        LinkBusiness(allowanceRow, providerSlot);
        InsertServiceOrdered(allowanceRow, serviceId);
    }

    /// <summary>Removes a freed allowance row from both intrusive lists in O(1).</summary>
    internal void Remove(int allowanceRow, int providerSlot, ResourceId service)
    {
        if (_stale || allowanceRow < 0)
        {
            return;
        }

        // Unlink from business list.
        if (providerSlot >= 0 && providerSlot < _businessHead.Length)
        {
            int target = allowanceRow + 1;
            int prev = 0;
            int cur = _businessHead[providerSlot];

            while (cur != 0)
            {
                if (cur == target)
                {
                    int next = _businessNext[allowanceRow];

                    if (prev == 0)
                    {
                        _businessHead[providerSlot] = next;
                    }
                    else
                    {
                        _businessNext[prev - 1] = next;
                    }

                    _businessNext[allowanceRow] = 0;
                    break;
                }

                prev = cur;
                cur = _businessNext[cur - 1];
            }
        }

        // Unlink from doubly-linked service list.
        int serviceId = service.Raw;

        if (serviceId > 0 && serviceId < _serviceHead.Length && allowanceRow < _serviceNext.Length)
        {
            int prev = _servicePrev[allowanceRow];
            int next = _serviceNext[allowanceRow];

            if (prev != 0)
            {
                _serviceNext[prev - 1] = next;
            }
            else if (_serviceHead[serviceId] == allowanceRow + 1)
            {
                _serviceHead[serviceId] = next;
            }

            if (next != 0)
            {
                _servicePrev[next - 1] = prev;
            }
            else if (_serviceTail[serviceId] == allowanceRow + 1)
            {
                _serviceTail[serviceId] = prev;
            }

            _servicePrev[allowanceRow] = 0;
            _serviceNext[allowanceRow] = 0;
        }
    }

    private void LinkBusiness(int row, int provider)
    {
        _businessNext[row] = _businessHead[provider];
        _businessHead[provider] = row + 1;
    }

    private void AppendService(int row, int serviceId)
    {
        int encoded = row + 1;
        int tail = _serviceTail[serviceId];

        _servicePrev[row] = tail;
        _serviceNext[row] = 0;

        if (tail == 0)
        {
            _serviceHead[serviceId] = encoded;
        }
        else
        {
            _serviceNext[tail - 1] = encoded;
        }

        _serviceTail[serviceId] = encoded;
    }

    private void InsertServiceOrdered(int row, int serviceId)
    {
        int tail = _serviceTail[serviceId];

        if (tail == 0 || tail - 1 < row)
        {
            AppendService(row, serviceId);
            return;
        }

        // Walk backward from tail to find the largest existing slot < row.
        int cursor = tail;

        while (cursor != 0 && cursor - 1 > row)
        {
            cursor = _servicePrev[cursor - 1];
        }

        int encoded = row + 1;

        if (cursor == 0)
        {
            int oldHead = _serviceHead[serviceId];
            _servicePrev[row] = 0;
            _serviceNext[row] = oldHead;
            _servicePrev[oldHead - 1] = encoded;
            _serviceHead[serviceId] = encoded;
            return;
        }

        int after = _serviceNext[cursor - 1];
        _servicePrev[row] = cursor;
        _serviceNext[row] = after;
        _serviceNext[cursor - 1] = encoded;

        if (after != 0)
        {
            _servicePrev[after - 1] = encoded;
        }
        else
        {
            _serviceTail[serviceId] = encoded;
        }
    }

    private static void EnsureArray(ref int[] array, int needed)
    {
        if (array.Length < needed)
        {
            array = new int[needed];
        }
    }

    private static void EnsureGrow(ref int[] array, int needed)
    {
        if (array.Length >= needed)
        {
            return;
        }

        int size = array.Length == 0 ? 8 : array.Length;

        while (size < needed)
        {
            size *= 2;
        }

        Array.Resize(ref array, size);
    }
}
