namespace Borough.Core.Rules;

using Borough.Core.Entities;
using Borough.Core.Tables;

/// <summary>
/// Derived per-Building civic occupancy counters (<see cref="VisitStage.Consultation"/>,
/// <see cref="VisitStage.Inpatient"/>, <see cref="VisitStage.HospitalOutbound"/>) and cached
/// health-Building roster replacing <see cref="CivicEngine.Occupied"/>'s O(C) scan and
/// <c>FindBed</c>'s all-Buildings scan.
/// </summary>
public sealed class CivicOccupancy
{
    private int[] _consultation = [];
    private int[] _inpatient = [];
    private int[] _hospitalOutbound = [];
    private int[] _healthBuildings = [];
    private int _healthCount;
    private bool _healthDirty = true;

    /// <summary>O(1) occupancy count for a tracked stage at <paramref name="building"/>.</summary>
    public int Count(int building, VisitStage stage)
    {
        if (building < 0)
        {
            return 0;
        }

        return stage switch
        {
            VisitStage.Consultation => building < _consultation.Length ? _consultation[building] : 0,
            VisitStage.Inpatient => building < _inpatient.Length ? _inpatient[building] : 0,
            VisitStage.HospitalOutbound => building < _hospitalOutbound.Length ? _hospitalOutbound[building] : 0,
            _ => 0,
        };
    }

    /// <summary>Returns true if <paramref name="stage"/> is tracked by O(1) counters.</summary>
    public static bool IsTracked(VisitStage stage) =>
        stage is VisitStage.Consultation or VisitStage.Inpatient or VisitStage.HospitalOutbound;

    /// <summary>Updates per-Building occupancy counters on a stage or provider change.</summary>
    public void OnStageOrProviderChanged(
        World world,
        VisitStage oldStage,
        Handle<Building> oldProvider,
        VisitStage newStage,
        Handle<Building> newProvider)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (oldStage == newStage && oldProvider == newProvider)
        {
            return;
        }

        if (IsTracked(oldStage) && world.Buildings.Rows.TryResolve(oldProvider, out int oldBuilding))
        {
            Adjust(oldBuilding, oldStage, -1);
        }

        if (IsTracked(newStage) && world.Buildings.Rows.TryResolve(newProvider, out int newBuilding))
        {
            Adjust(newBuilding, newStage, 1);
        }
    }

    /// <summary>Zeroes counters for a demolished Building slot and invalidates the health roster.</summary>
    public void ClearBuilding(int building)
    {
        if (building >= 0)
        {
            if (building < _consultation.Length) { _consultation[building] = 0; }
            if (building < _inpatient.Length) { _inpatient[building] = 0; }
            if (building < _hospitalOutbound.Length) { _hospitalOutbound[building] = 0; }
        }

        _healthDirty = true;
    }

    /// <summary>Marks the cached health-Building list stale.</summary>
    public void InvalidateHealthBuildings() => _healthDirty = true;

    /// <summary>
    /// Live Buildings whose kind serves <see cref="Need.Health"/>, in ascending slot order.
    /// </summary>
    public ReadOnlySpan<int> HealthBuildings(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (_healthDirty)
        {
            RebuildHealthBuildings(world);
        }

        return _healthBuildings.AsSpan(0, _healthCount);
    }

    /// <summary>Clears and rebuilds all counters and the health-Building list from saved state.</summary>
    public void Rebuild(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        int buildingSlots = world.Buildings.Rows.SlotCount;
        EnsureCapacity(buildingSlots);
        Array.Clear(_consultation);
        Array.Clear(_inpatient);
        Array.Clear(_hospitalOutbound);

        CivicTable civic = world.Civic;
        for (int row = 0; row < civic.Rows.SlotCount; row++)
        {
            if (!civic.Rows.IsLive(row))
            {
                continue;
            }

            var stage = (VisitStage)civic.Stage[row];
            if (IsTracked(stage) && world.Buildings.Rows.TryResolve(civic.Provider[row], out int building))
            {
                Adjust(building, stage, 1);
            }
        }

        _healthDirty = true;
    }

    private void RebuildHealthBuildings(World world)
    {
        _healthCount = 0;
        BuildingTable buildings = world.Buildings;
        Ruleset rules = world.Rules;

        for (int b = 0; b < buildings.Rows.SlotCount; b++)
        {
            if (!buildings.Rows.IsLive(b) || rules.ServedBy(buildings.Kind[b]) != Need.Health)
            {
                continue;
            }

            if (_healthCount == _healthBuildings.Length)
            {
                Array.Resize(ref _healthBuildings, _healthBuildings.Length == 0 ? 16 : checked(_healthBuildings.Length * 2));
            }

            _healthBuildings[_healthCount++] = b;
        }

        _healthDirty = false;
    }

    private void Adjust(int building, VisitStage stage, int delta)
    {
        EnsureCapacity(building + 1);

        switch (stage)
        {
            case VisitStage.Consultation:
                _consultation[building] += delta;
                break;
            case VisitStage.Inpatient:
                _inpatient[building] += delta;
                break;
            case VisitStage.HospitalOutbound:
                _hospitalOutbound[building] += delta;
                break;
        }
    }

    private void EnsureCapacity(int needed)
    {
        if (_consultation.Length >= needed)
        {
            return;
        }

        int size = _consultation.Length == 0 ? 64 : _consultation.Length;
        while (size < needed)
        {
            size = checked(size * 2);
        }

        Array.Resize(ref _consultation, size);
        Array.Resize(ref _inpatient, size);
        Array.Resize(ref _hospitalOutbound, size);
    }
}
