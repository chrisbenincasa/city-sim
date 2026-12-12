using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;
namespace Borough.Core.Rules;

public enum VisitStage : byte
{
    None, SchoolPlanned, SchoolOutbound, SchoolPresent, Returning,
    Waiting, Booked, ClinicOutbound, Consultation, AwaitingBed, HospitalOutbound, Inpatient, ConsultationQueue,
}
public enum CareEventKind : byte
{
    Ill, Worsened, Requested, Booked, Postponed, Unreachable, NoBed, Admitted,
    Treated, Discharged, Recovered, DiedAwaitingBed, Died, MissedWork, SwitchedClinic,
    SchoolDeparted, SchoolAttended, Returned, FacilityLost, NoAppointment,
}
public readonly record struct CareReading(int Sick, int Serious, int Waiting, int Booked, int Treating,
    int AwaitingBed, int Inpatient, int Beds, int TreatmentPlaces, int DeathsAwaitingBed, long MissedTicks, long LostWages);

public sealed class CivicEngine : IComparer<int>
{
    public RouteWork? RouteWork { get; set; }
    public Action<CareEventKind>? EventObserved { get; set; }
    private readonly World _world;
    private readonly TripEngine _trips;
    private readonly CommuteEngine _commutes;
    private readonly Dictionary<int, int> _calendar = new();
    private int[] _calendarSlots = [];
    private int _calendarUsed;
    private long _statsDay = -1;
    private int _statsRow = -1;
    private int _statsWindow;
    private int[] _order = [];
    private long[] _priority = [];
    private ulong[] _oldBookings = [];
    private int[] _familyRetireScratch = new int[64];
    private int[] _unregisteredScratch = new int[64];
    private int[] _wheelScratch = new int[64];
    private int[] _bucketScratch = new int[64];
    private int[] _retireScratch = new int[64];
    private int[] _stepUnion = new int[64];
    private int[] _visitedStamp = [];
    private int[] _progressDueStamp = [];
    private int[] _routineDueStamp = [];
    private int _stepGen;
    private bool _hasStepped;
    private Ticks _lastSteppedTick;

    // Derived per-row Booked travel-time cache keyed by (from, clinic, mode, Roads.Version, CivicCacheVersion, CrossingCost).
    private int[] _bookedFrom = [];
    private int[] _bookedClinic = [];
    private byte[] _bookedMode = [];
    private uint[] _bookedRoadVer = [];
    private ulong[] _bookedCacheVer = [];
    private int[] _bookedCrossing = [];
    private TravelTime[] _bookedCost = [];

    private CivicTable State => _world.Civic;
    private FamilyCareTable Families => _world.FamilyCare;
    private CareRuleset Rules => _world.Rules.Care;

    public CivicEngine(World world, TripEngine trips, CommuteEngine commutes)
    {
        _world = world; _trips = trips; _commutes = commutes;
    }

    public static bool TooIllToWork(World world, int citizen) => world.Rules.Care.Runs
        && world.Citizens.IllnessSeverity[citizen] >= world.Rules.Care.SeriousSeverity;

    public int RowOf(int citizen) => _world.Citizens.CivicRow[citizen] - 1;

    private int Ensure(int citizen, Ticks tick)
    {
        int existing = _world.Citizens.CivicRow[citizen];
        if (existing != 0) { return existing - 1; }
        _world.UnregisteredCivic.Remove(citizen);
        ulong id = _world.Citizens.Rows.IdAt(citizen);
        int row = State.Rows.Resolve(State.Rows.Allocate());
        _world.Citizens.CivicRow[citizen] = row + 1;
        State.Citizen[row] = _world.Citizens.Rows.At(citizen);
        State.Household[row] = _world.Citizens.HouseholdOf[citizen];
        State.SchoolDay[row] = -1; State.LastMissedDay[row] = -1; State.LastWaitDay[row] = -1;
        State.ProgressAt[row] = tick + new Ticks(Randomness.Draw(_world.Key, id, Ticks.Zero,
            PurposeTag.IllnessCadence) % Ticks.PerDay + 1);
        if (Rules.Runs)
        {
            State.RoutineAt[row] = tick + new Ticks(Randomness.Draw(_world.Key, id, Ticks.Zero,
                PurposeTag.RoutineCare) % ((ulong)Rules.RoutineDays * Ticks.PerDay) + 1);
            _world.CivicProgressWheel.ArmByDay(row, tick, State.ProgressAt[row], State.ProgressNext.Span);
            _world.CivicRoutineWheel.ArmByDay(row, tick, State.RoutineAt[row], State.RoutineNext.Span);
        }
        if (row < _bookedCacheVer.Length) { _bookedCacheVer[row] = 0; }
        SyncActive(row, citizen);
        return row;
    }

    private int Family(int hh)
    {
        int existing = _world.Households.FamilyCareRow[hh];
        if (existing != 0) { return existing - 1; }
        int row = Families.Rows.Resolve(Families.Rows.Allocate());
        _world.Households.FamilyCareRow[hh] = row + 1;
        Families.Household[row] = _world.Households.Rows.At(hh); Families.LastExcessDay[row] = -1;
        return row;
    }

    public void Step(Ticks tick)
    {
        if (Rules.Runs) { DailyStats(tick); }
        if (Rules.Runs && tick.Raw % (ulong)Rules.Interval == 0)
        {
            int newCount = _world.UnregisteredCivic.DrainOrdered(ref _unregisteredScratch);
            for (int i = 0; i < newCount; i++)
            {
                int c = _unregisteredScratch[i];
                if (_world.Citizens.Rows.IsLive(c)) { Ensure(c, tick); }
            }
        }

        int slotCount = State.Rows.SlotCount;
        EnsureStampCapacity(slotCount);
        _stepGen++;
        if (_stepGen == int.MaxValue)
        {
            Array.Clear(_visitedStamp);
            Array.Clear(_progressDueStamp);
            Array.Clear(_routineDueStamp);
            _stepGen = 1;
        }

        int unionCount = 0;

        if (Rules.Runs)
        {
            int progCount = DrainWheel(
                _world.CivicProgressWheel, State.ProgressAt.Span, State.ProgressNext.Span, tick, isProgress: true);
            for (int i = 0; i < progCount; i++)
            {
                int row = _wheelScratch[i];
                _progressDueStamp[row] = _stepGen;
                AddToUnion(row, ref unionCount);
            }

            int routCount = DrainWheel(
                _world.CivicRoutineWheel, State.RoutineAt.Span, State.RoutineNext.Span, tick, isProgress: false);
            for (int i = 0; i < routCount; i++)
            {
                int row = _wheelScratch[i];
                _routineDueStamp[row] = _stepGen;
                AddToUnion(row, ref unionCount);
            }
        }

        _hasStepped = true;
        _lastSteppedTick = tick;

        foreach (int row in _world.CivicActive.WalkOrdered())
        {
            AddToUnion(row, ref unionCount);
        }

        int retiredCount = _world.PendingCivicRetire.DrainOrdered(
            State.RetirePrev, State.RetireNext, ref _retireScratch);
        for (int i = 0; i < retiredCount; i++)
        {
            AddToUnion(_retireScratch[i], ref unionCount);
        }

        if (unionCount > 1)
        {
            _stepUnion.AsSpan(0, unionCount).Sort();
        }

        for (int i = 0; i < unionCount; i++)
        {
            int row = _stepUnion[i];
            if (!State.Rows.IsLive(row)) { continue; }
            bool poppedProgress = _progressDueStamp[row] == _stepGen;
            bool poppedRoutine = _routineDueStamp[row] == _stepGen;

            if (!_world.Citizens.Rows.TryResolve(State.Citizen[row], out int citizen))
            {
                FreeCivicRow(row, tick, poppedProgress, poppedRoutine);
                continue;
            }

            State.Household[row] = _world.Citizens.HouseholdOf[citizen];

            if (Rules.Runs && tick >= State.ProgressAt[row])
            {
                if (!poppedProgress && State.ProgressAt[row].Raw != 0)
                {
                    DisarmProgress(row, tick, State.ProgressAt[row]);
                }
                State.ProgressAt[row] = tick + new Ticks(Ticks.PerDay);
                _world.CivicProgressWheel.ArmByDay(row, tick, State.ProgressAt[row], State.ProgressNext.Span);
                poppedProgress = false;
                Progress(row, citizen, tick, ref poppedRoutine);
                if (!_world.Citizens.Rows.IsLive(citizen)) { continue; }
            }
            else if (poppedProgress && Rules.Runs && State.ProgressAt[row].Raw != 0)
            {
                _world.CivicProgressWheel.ArmByDay(row, tick, State.ProgressAt[row], State.ProgressNext.Span);
                poppedProgress = false;
            }

            Continue(row, citizen, tick, ref poppedRoutine);

            if (poppedRoutine && Rules.Runs && Stage(row) == VisitStage.None && State.RoutineAt[row].Raw != 0)
            {
                Ticks armNow = State.RoutineAt[row] <= tick ? tick + new Ticks(1) : tick;
                _world.CivicRoutineWheel.ArmByDay(row, armNow, State.RoutineAt[row], State.RoutineNext.Span);
            }

            if (Rules.Runs) { MissWork(row, citizen, tick); }
            SyncActive(row, citizen);
        }

        if (Rules.Runs && tick.Raw % (ulong)Rules.Interval == 0)
        {
            Schedule(tick);
            CleanFamilies();
        }
    }

    private int DrainWheel(
        TwoLevelWheel<DerivedWheelBuckets> wheel,
        ReadOnlySpan<Ticks> dueCol,
        Span<int> nextCol,
        Ticks tick,
        bool isProgress)
    {
        if (_hasStepped && tick.Raw == _lastSteppedTick.Raw + 1UL)
        {
            wheel.CascadeDue(tick, dueCol, nextCol);
            return wheel.DrainDue(tick, nextCol, ref _wheelScratch);
        }

        if (_hasStepped && tick.Raw > _lastSteppedTick.Raw + 1UL)
        {
            ulong gap = tick.Raw - _lastSteppedTick.Raw;
            int total = 0;

            if (gap <= (ulong)EventWheel.Size)
            {
                for (ulong t = _lastSteppedTick.Raw + 1UL; t <= tick.Raw; t++)
                {
                    var current = new Ticks(t);
                    wheel.CascadeDue(current, dueCol, nextCol);
                    int n = wheel.DrainDue(current, nextCol, ref _bucketScratch);
                    if (n > 0)
                    {
                        EnsureIntCapacity(ref _wheelScratch, total + n);
                        _bucketScratch.AsSpan(0, n).CopyTo(_wheelScratch.AsSpan(total));
                        total += n;
                    }
                }

                return total;
            }

            // Large manual clock jump in a unit test: sweep rows directly.
            for (int row = 0; row < State.Rows.SlotCount; row++)
            {
                if (!State.Rows.IsLive(row)) { continue; }
                if (!isProgress && Stage(row) != VisitStage.None) { continue; }
                Ticks due = dueCol[row];
                if (due.Raw == 0 || due > tick) { continue; }
                if (wheel.Disarm(row, due, nextCol) || wheel.DisarmByDay(row, _lastSteppedTick, due, nextCol))
                {
                    EnsureIntCapacity(ref _wheelScratch, total + 1);
                    _wheelScratch[total++] = row;
                }
            }

            return total;
        }

        wheel.CascadeDue(tick, dueCol, nextCol);
        return wheel.DrainDue(tick, nextCol, ref _wheelScratch);
    }

    private void AddToUnion(int row, ref int unionCount)
    {
        if (_visitedStamp[row] == _stepGen) { return; }
        _visitedStamp[row] = _stepGen;
        EnsureIntCapacity(ref _stepUnion, unionCount + 1);
        _stepUnion[unionCount++] = row;
    }

    private void EnsureStampCapacity(int needed)
    {
        if (_visitedStamp.Length >= needed) { return; }
        int size = _visitedStamp.Length == 0 ? 64 : _visitedStamp.Length;
        while (size < needed) { size = checked(size * 2); }
        Array.Resize(ref _visitedStamp, size);
        Array.Resize(ref _progressDueStamp, size);
        Array.Resize(ref _routineDueStamp, size);
    }

    private static void EnsureIntCapacity(ref int[] buffer, int needed)
    {
        if (buffer.Length >= needed) { return; }
        int size = buffer.Length == 0 ? 64 : buffer.Length;
        while (size < needed) { size = checked(size * 2); }
        Array.Resize(ref buffer, size);
    }

    private void SetStage(int row, VisitStage newStage, int citizen, Ticks tick, bool alreadyPoppedRoutine = false)
    {
        VisitStage oldStage = (VisitStage)State.Stage[row];
        if (oldStage == newStage) { return; }

        State.Stage[row] = (byte)newStage;
        _world.CivicOccupancy.OnStageOrProviderChanged(_world, oldStage, State.Provider[row], newStage, State.Provider[row]);

        if (Rules.Runs && State.RoutineAt[row].Raw != 0)
        {
            if (oldStage == VisitStage.None && newStage != VisitStage.None)
            {
                if (!alreadyPoppedRoutine)
                {
                    DisarmRoutine(row, tick, State.RoutineAt[row]);
                }
            }
            else if (oldStage != VisitStage.None && newStage == VisitStage.None)
            {
                Ticks armNow = State.RoutineAt[row] <= tick ? tick + new Ticks(1) : tick;
                _world.CivicRoutineWheel.ArmByDay(row, armNow, State.RoutineAt[row], State.RoutineNext.Span);
            }
        }

        if (citizen >= 0)
        {
            SyncActive(row, citizen);
        }
        else if (newStage != VisitStage.None)
        {
            _world.CivicActive.Add(row);
        }
    }

    private void SetProvider(int row, Handle<Building> newProvider)
    {
        Handle<Building> oldProvider = State.Provider[row];
        if (oldProvider == newProvider) { return; }
        State.Provider[row] = newProvider;
        _world.CivicOccupancy.OnStageOrProviderChanged(_world, Stage(row), oldProvider, Stage(row), newProvider);
    }

    private void SetIllnessSeverity(int row, int citizen, int severity)
    {
        _world.Citizens.IllnessSeverity[citizen] = severity;
        SyncActive(row, citizen);
    }

    private void SetRoutineAt(int row, Ticks newRoutine, Ticks tick)
    {
        if (Rules.Runs && Stage(row) == VisitStage.None && State.RoutineAt[row].Raw != 0)
        {
            DisarmRoutine(row, tick, State.RoutineAt[row]);
        }

        State.RoutineAt[row] = newRoutine;

        if (Rules.Runs && Stage(row) == VisitStage.None && newRoutine.Raw != 0)
        {
            Ticks armNow = newRoutine <= tick ? tick + new Ticks(1) : tick;
            _world.CivicRoutineWheel.ArmByDay(row, armNow, newRoutine, State.RoutineNext.Span);
        }
    }

    private void SyncActive(int row, int citizen)
    {
        bool active = Stage(row) != VisitStage.None
            || _world.Citizens.IllnessSeverity[citizen] > 0
            || State.Household[row] != _world.Citizens.HouseholdOf[citizen];
        if (active)
        {
            _world.CivicActive.Add(row);
        }
        else
        {
            _world.CivicActive.Remove(row);
        }
    }

    private void DisarmProgress(int row, Ticks tick, Ticks due)
    {
        Span<int> next = State.ProgressNext.Span;
        if (!_world.CivicProgressWheel.DisarmByDay(row, tick, due, next))
        {
            _world.CivicProgressWheel.Disarm(row, due, next);
        }
    }

    private void DisarmRoutine(int row, Ticks tick, Ticks due)
    {
        Span<int> next = State.RoutineNext.Span;
        if (!_world.CivicRoutineWheel.DisarmByDay(row, tick, due, next))
        {
            _world.CivicRoutineWheel.Disarm(row, due, next);
        }
    }

    private void FreeCivicRow(int row, Ticks tick, bool alreadyPoppedProgress, bool alreadyPoppedRoutine)
    {
        VisitStage stage = Stage(row);
        _world.CivicOccupancy.OnStageOrProviderChanged(_world, stage, State.Provider[row], VisitStage.None, default);
        _world.CivicActive.Remove(row);
        _world.PendingCivicRetire.Remove(row, State.RetirePrev, State.RetireNext);

        if (Rules.Runs)
        {
            if (!alreadyPoppedProgress && State.ProgressAt[row].Raw != 0)
            {
                DisarmProgress(row, tick, State.ProgressAt[row]);
            }

            if (!alreadyPoppedRoutine && stage == VisitStage.None && State.RoutineAt[row].Raw != 0)
            {
                DisarmRoutine(row, tick, State.RoutineAt[row]);
            }
        }

        if (row < _bookedCacheVer.Length) { _bookedCacheVer[row] = 0; }
        State.Rows.Free(State.Rows.At(row));
    }

    public bool ScheduleSchool(int citizen, int home, int school, Ticks tick, int day)
    {
        int row = Ensure(citizen, tick);
        if (Stage(row) != VisitStage.None || TooIllToWork(_world, citizen)) { return false; }
        SchoolRuleset rules = _world.Rules.School;
        if (!new WeeklyHours(rules.Days, 0, 24).Includes(WeeklyHours.DayOf((long)tick.Raw))) { return false; }
        ulong id = _world.Buildings.Rows.IdAt(school);
        int bell = DrawMinute(id, rules.BellEarliest, rules.BellLatest, PurposeTag.SchoolBell);
        int dismissal = DrawMinute(id, rules.DismissEarliest, rules.DismissLatest, PurposeTag.SchoolDismissal);
        ulong start = tick.Raw - tick.Raw % Ticks.PerDay;
        TravelTime cost = Cost(home, school, citizen);
        if (cost.IsImpassable || !_world.Rules.Trips.WithinBudget(cost)) { return false; }
        ulong bellAt = start + (ulong)ClockMinute(bell);
        ulong travel = cost.ToTicksFloor().Raw + 1;
        State.NextAt[row] = new Ticks(bellAt > travel ? bellAt - travel : tick.Raw);
        State.EndsAt[row] = new Ticks(start + (ulong)ClockMinute(dismissal));
        State.SchoolDay[row] = day;
        SetProvider(row, _world.Buildings.Rows.At(school));
        State.Place[row] = _world.Buildings.Rows.At(home);
        SetStage(row, VisitStage.SchoolPlanned, citizen, tick);
        return true;
    }

    private int DrawMinute(ulong id, int first, int last, PurposeTag purpose) => first
        + (int)(Randomness.Draw(_world.Key, id, Ticks.Zero, purpose) % (ulong)(last - first + 1));

    public static int ClockMinute(int minute) => Ticks.AtMinute(
        (minute - Ticks.DayBeginsAtHour * 60 + Ticks.MinutesPerDay) % Ticks.MinutesPerDay);

    private VisitStage Stage(int row) => (VisitStage)State.Stage[row];

    private bool Home(int row, out int home) => _world.Households.Rows.TryResolve(State.Household[row], out int hh)
        && _world.Buildings.Rows.TryResolve(_world.Households.Dwelling[hh], out home) ? true : NoHome(out home);

    private static bool NoHome(out int home) { home = -1; return false; }

    private int Location(int row, int citizen)
    {
        if ((CitizenActivity)_world.Citizens.Activity[citizen] == CitizenActivity.AtWork
            && _world.Businesses.Rows.TryResolve(_world.Citizens.Workplace[citizen], out int work)
            && _world.Buildings.Rows.TryResolve(_world.Businesses.Building[work], out int building)) { return building; }
        return Home(row, out int home) ? home : -1;
    }

    private void Continue(int row, int citizen, Ticks tick, ref bool poppedRoutine)
    {
        VisitStage stage = Stage(row);
        if (Rules.Runs && TooIllToWork(_world, citizen)
            && (CitizenActivity)_world.Citizens.Activity[citizen] == CitizenActivity.AtWork
            && stage is VisitStage.None or VisitStage.Waiting or VisitStage.Booked)
        {
            int workplace = Location(row, citizen);
            if (workplace >= 0) { State.Place[row] = _world.Buildings.Rows.At(workplace); Return(row, citizen, tick, poppedRoutine); poppedRoutine = false; return; }
        }
        if (Rules.Runs && stage == VisitStage.None && State.RoutineAt[row].Raw != 0
            && (tick >= State.RoutineAt[row] || _world.Citizens.IllnessSeverity[citizen] > 0 && tick >= State.TreatedUntil[row]))
        { RequestInternal(row, citizen, tick, poppedRoutine); poppedRoutine = false; stage = Stage(row); }
        CitizenActivity activity = (CitizenActivity)_world.Citizens.Activity[citizen];
        if (!Rules.Runs && stage is VisitStage.Waiting or VisitStage.Booked or VisitStage.AwaitingBed)
        { State.AdmissionWanted[row] = 0; SetStage(row, VisitStage.None, citizen, tick); return; }
        if (!Rules.Runs && stage is VisitStage.Consultation or VisitStage.ConsultationQueue or VisitStage.Inpatient)
        { State.AdmissionWanted[row] = 0; Return(row, citizen, tick); return; }
        if (stage is VisitStage.SchoolOutbound or VisitStage.ClinicOutbound or VisitStage.HospitalOutbound or VisitStage.Returning)
        {
            if (activity == CitizenActivity.ServiceTravelling) { return; }
            bool arrived = (TripFate)_world.Citizens.LastTripFate[citizen] == TripFate.Completed;
            if (arrived) { State.Place[row] = State.Destination[row]; }
            if (stage == VisitStage.Returning)
            {
                if (arrived && Home(row, out int home) && State.Place[row] == _world.Buildings.Rows.At(home))
                { Finish(row, citizen, tick); }
                else if (tick >= State.NextAt[row]) { Return(row, citizen, tick); }
                return;
            }
            if (!arrived)
            {
                Trace(row, CareEventKind.Unreachable, tick);
                if (stage == VisitStage.HospitalOutbound) { SetStage(row, VisitStage.AwaitingBed, citizen, tick); }
                else { Return(row, citizen, tick); }
                return;
            }
            if (stage == VisitStage.SchoolOutbound)
            {
                SetStage(row, VisitStage.SchoolPresent, citizen, tick);
                _world.SetCitizenActivity(citizen, CitizenActivity.AtSchool);
                Trace(row, CareEventKind.SchoolAttended, tick);
            }
            else if (stage == VisitStage.ClinicOutbound)
            { SetStage(row, VisitStage.ConsultationQueue, citizen, tick); }
            else
            {
                SetStage(row, VisitStage.Inpatient, citizen, tick);
                _world.SetCitizenActivity(citizen, CitizenActivity.InHospital);
                Trace(row, CareEventKind.Admitted, tick);
            }
            stage = Stage(row);
        }
        if (stage == VisitStage.SchoolPlanned && tick >= State.NextAt[row])
        {
            if (activity != CitizenActivity.AtHome || TooIllToWork(_world, citizen)
                || !_world.Buildings.Rows.TryResolve(State.Provider[row], out int school) || !Usable(school, Need.Education)
                || !Home(row, out int home))
            { SetStage(row, VisitStage.None, citizen, tick); return; }
            SetStage(row, VisitStage.SchoolOutbound, citizen, tick);
            Trace(row, CareEventKind.SchoolDeparted, tick);
            Travel(row, citizen, home, school, TripPurpose.School, tick); return;
        }
        if (stage == VisitStage.SchoolPresent && (tick >= State.EndsAt[row]
            || !_world.Buildings.Rows.TryResolve(State.Provider[row], out int standingSchool) || !Usable(standingSchool, Need.Education)))
        {
            if (_world.Households.Rows.TryResolve(State.Household[row], out int hh) && tick >= State.EndsAt[row])
            {
                RuleEngine.Write(_world.Households.Education, hh, _world.Households.Education[hh]
                    + _world.Rules.Needs.EducationRecover, _world.Rules.Needs.Floor);

                if (_world.Buildings.Rows.TryResolve(State.Provider[row], out int attended))
                {
                    _world.RecordAttendance(citizen, attended);
                }
            }
            Return(row, citizen, tick); return;
        }
        if (stage == VisitStage.Booked)
        {
            if (!_world.Buildings.Rows.TryResolve(State.Provider[row], out int clinic) || !Usable(clinic, Need.Health))
            { RequestInternal(row, citizen, tick, false); Trace(row, CareEventKind.FacilityLost, tick); return; }
            int from = Location(row, citizen);
            if (from < 0 || activity is not (CitizenActivity.AtHome or CitizenActivity.AtWork)) { return; }
            TravelTime cost = BookedCost(row, from, clinic, citizen);
            if (cost.IsImpassable || !_world.Rules.Trips.WithinBudget(cost))
            { SetStage(row, VisitStage.Waiting, citizen, tick); Trace(row, CareEventKind.Unreachable, tick); return; }
            if (tick.Raw + cost.ToTicksFloor().Raw + 1 < State.NextAt[row].Raw) { return; }
            SetStage(row, VisitStage.ClinicOutbound, citizen, tick);
            Travel(row, citizen, from, clinic, TripPurpose.Care, tick); return;
        }
        if (stage is VisitStage.ConsultationQueue or VisitStage.Consultation or VisitStage.Inpatient)
        {
            if (!_world.Buildings.Rows.TryResolve(State.Provider[row], out int provider) || !Usable(provider, Need.Health))
            { Trace(row, CareEventKind.FacilityLost, tick); Return(row, citizen, tick); return; }
            if (stage == VisitStage.ConsultationQueue && tick >= State.NextAt[row]
                && _world.Rules.Kind(_world.Buildings.Kind[provider]).CareHours.IsOpen(tick)
                && Occupied(provider, VisitStage.Consultation) < TreatmentPlaces(provider))
            {
                SetStage(row, VisitStage.Consultation, citizen, tick);
                State.EndsAt[row] = tick + new Ticks(Rules.VisitTicks);
                _world.SetCitizenActivity(citizen, CitizenActivity.InTreatment);
            }
            else if (stage == VisitStage.Consultation && tick >= State.EndsAt[row])
            {
                bool admit = NeedsBed(citizen);
                Treat(row, citizen, tick);
                if (admit)
                {
                    State.AdmissionWanted[row] = 1;
                    SetStage(row, VisitStage.AwaitingBed, citizen, tick);
                    if (State.RequestedAt[row].Raw == 0) { State.RequestedAt[row] = tick + new Ticks(1); }
                    FindBed(row, citizen, tick);
                }
                else { Return(row, citizen, tick); }
            }
            else if (stage == VisitStage.Inpatient && !NeedsBed(citizen))
            { State.AdmissionWanted[row] = 0; Trace(row, CareEventKind.Discharged, tick); Return(row, citizen, tick); }
        }
        if (Stage(row) == VisitStage.AwaitingBed && tick >= State.NextAt[row]) { FindBed(row, citizen, tick); }
    }

    private TravelTime BookedCost(int row, int from, int clinic, int citizen)
    {
        TravelMode mode = _world.ModeOf(citizen);
        uint roadVer = _world.Roads.Version;
        ulong cacheVer = _world.CivicCacheVersion;
        int crossing = _world.Rules.Trips.CrossingCost.Raw;

        if (row < _bookedCacheVer.Length
            && _bookedCacheVer[row] == cacheVer
            && _bookedRoadVer[row] == roadVer
            && _bookedFrom[row] == from
            && _bookedClinic[row] == clinic
            && _bookedMode[row] == (byte)mode
            && _bookedCrossing[row] == crossing)
        {
            return _bookedCost[row];
        }

        TravelTime cost = Cost(from, clinic, citizen);
        EnsureBookedCacheCapacity(row + 1);
        _bookedFrom[row] = from;
        _bookedClinic[row] = clinic;
        _bookedMode[row] = (byte)mode;
        _bookedRoadVer[row] = roadVer;
        _bookedCacheVer[row] = cacheVer;
        _bookedCrossing[row] = crossing;
        _bookedCost[row] = cost;
        return cost;
    }

    private void EnsureBookedCacheCapacity(int needed)
    {
        if (_bookedCacheVer.Length >= needed) { return; }
        int size = _bookedCacheVer.Length == 0 ? 64 : _bookedCacheVer.Length;
        while (size < needed) { size = checked(size * 2); }
        Array.Resize(ref _bookedFrom, size);
        Array.Resize(ref _bookedClinic, size);
        Array.Resize(ref _bookedMode, size);
        Array.Resize(ref _bookedRoadVer, size);
        Array.Resize(ref _bookedCacheVer, size);
        Array.Resize(ref _bookedCrossing, size);
        Array.Resize(ref _bookedCost, size);
    }

    private bool NeedsBed(int citizen)
    {
        int severity = _world.Citizens.IllnessSeverity[citizen];
        int poor = _world.Households.Rows.TryResolve(_world.Citizens.HouseholdOf[citizen], out int hh)
            ? -_world.Households.Health[hh] : 0;
        return severity >= Rules.AdmissionSeverity || severity >= Rules.SeriousSeverity
            && poor >= Rules.AdmissionSeverity;
    }

    public void Request(int row, Ticks tick)
    {
        int citizen = _world.Citizens.Rows.TryResolve(State.Citizen[row], out int c) ? c : -1;
        RequestInternal(row, citizen, tick, alreadyPoppedRoutine: false);
    }

    private void RequestInternal(int row, int citizen, Ticks tick, bool alreadyPoppedRoutine)
    {
        if (Stage(row) is VisitStage.Consultation or VisitStage.Inpatient or VisitStage.ClinicOutbound
            or VisitStage.HospitalOutbound or VisitStage.AwaitingBed or VisitStage.ConsultationQueue) { return; }
        State.SchoolDay[row] = -1;
        SetStage(row, VisitStage.Waiting, citizen, tick, alreadyPoppedRoutine);
        if (State.RequestedAt[row].Raw == 0)
        { State.RequestedAt[row] = tick + new Ticks(1); Trace(row, CareEventKind.Requested, tick); }
    }

    private void Progress(int row, int citizen, Ticks tick, ref bool poppedRoutine)
    {
        int severity = _world.Citizens.IllnessSeverity[citizen];
        ulong id = _world.Citizens.Rows.IdAt(citizen);
        if (severity == 0)
        {
            int poor = _world.Households.Rows.TryResolve(State.Household[row], out int hh) ? -_world.Households.Health[hh] : 0;
            long chance = Rules.IllnessPerThousand + (long)poor * Rules.HealthRiskPerThousand;
            if ((long)(Randomness.Draw(_world.Key, id, tick, PurposeTag.IllnessOnset) % 1000) >= chance) { return; }
            severity = Rules.InitialSeverity; State.IllSince[row] = tick + new Ticks(1);
            SetIllnessSeverity(row, citizen, severity);
            Trace(row, CareEventKind.Ill, tick);
        }
        else
        {
            bool treated = Stage(row) == VisitStage.Inpatient || tick < State.TreatedUntil[row];
            bool deteriorates = !treated && Randomness.Draw(_world.Key, id, tick, PurposeTag.IllnessProgress) % 100
                < (ulong)Rules.DeteriorationPercent;
            int next = severity + (deteriorates ? Rules.DeteriorationPerDay
                : -(treated ? Rules.TreatedRecoveryPerDay : Rules.RecoveryPerDay));
            if (next < 0) { next = 0; }
            if (next > Rules.DeathSeverity) { next = Rules.DeathSeverity; }
            SetIllnessSeverity(row, citizen, next);
            if (next > severity) { Trace(row, CareEventKind.Worsened, tick); }
            if (next == 0) { State.IllSince[row] = default; Trace(row, CareEventKind.Recovered, tick); }
            severity = next;
            if (!treated && severity >= Rules.DeathSeverity
                && (CitizenActivity)_world.Citizens.Activity[citizen] != CitizenActivity.ServiceTravelling
                && (CitizenActivity)_world.Citizens.Activity[citizen] is CitizenActivity.AtHome or CitizenActivity.InHospital or CitizenActivity.ServiceStopped)
            {
                ulong waitingDays = State.IllSince[row].Raw == 0 ? 0 : (ulong)IntegerMath.FloorDiv(
                    (long)(tick.Raw + 1 - State.IllSince[row].Raw), Ticks.PerDay);
                ulong risk = (ulong)Rules.DeathPerThousand * (waitingDays + 1);
                if (Randomness.Draw(_world.Key, id, tick, PurposeTag.IllnessDeath) % 1000 < risk)
                {
                    Trace(row, State.AdmissionWanted[row] != 0 ? CareEventKind.DiedAwaitingBed : CareEventKind.Died, tick);
                    _world.Citizens.CivicRow[citizen] = 0;
                    _world.DieCitizen(State.Citizen[row]);
                    FreeCivicRow(row, tick, alreadyPoppedProgress: false, alreadyPoppedRoutine: poppedRoutine);
                    return;
                }
            }
        }
        if (severity > 0 && Stage(row) == VisitStage.None) { RequestInternal(row, citizen, tick, poppedRoutine); poppedRoutine = false; }
        if (TooIllToWork(_world, citizen) && (CitizenActivity)_world.Citizens.Activity[citizen] == CitizenActivity.AtWork
            && Stage(row) is VisitStage.None or VisitStage.Waiting or VisitStage.Booked)
        {
            int from = Location(row, citizen); State.Place[row] = _world.Buildings.Rows.At(from);
            Return(row, citizen, tick, poppedRoutine); poppedRoutine = false;
        }
    }

    private void Treat(int row, int citizen, Ticks tick)
    {
        int before = _world.Citizens.IllnessSeverity[citizen];
        int severity = before - Rules.TreatedRecoveryPerDay;
        SetIllnessSeverity(row, citizen, severity > 0 ? severity : 0);
        State.TreatedUntil[row] = tick + new Ticks(Ticks.PerDay);
        SetRoutineAt(row, tick + new Ticks((ulong)Rules.RoutineDays * Ticks.PerDay), tick);
        State.RequestedAt[row] = default;
        if (_world.Households.Rows.TryResolve(State.Household[row], out int hh))
        {
            int family = Family(hh);
            if (Families.Habitual[family].IsNone || Families.ExcessWaits[family] >= Rules.SwitchAfterWaits)
            {
                bool changed = !Families.Habitual[family].IsNone && Families.Habitual[family] != State.Provider[row];
                Families.Habitual[family] = State.Provider[row]; Families.ExcessWaits[family] = 0;
                if (changed) { Trace(row, CareEventKind.SwitchedClinic, tick); }
            }
        }
        Trace(row, CareEventKind.Treated, tick);
        if (before > 0 && severity <= 0)
        { State.IllSince[row] = default; Trace(row, CareEventKind.Recovered, tick); }
    }

    private void FindBed(int row, int citizen, Ticks tick)
    {
        if (!NeedsBed(citizen)) { State.AdmissionWanted[row] = 0; Return(row, citizen, tick); return; }
        int from = _world.Buildings.Rows.TryResolve(State.Place[row], out int place) ? place : Location(row, citizen);
        int chosen = -1; int best = int.MaxValue;
        ReadOnlySpan<int> healthBuildings = _world.CivicOccupancy.HealthBuildings(_world);
        for (int i = 0; i < healthBuildings.Length; i++)
        {
            int b = healthBuildings[i];
            if (!Usable(b, Need.Health) || Beds(b) <= Occupied(b, VisitStage.Inpatient) + Occupied(b, VisitStage.HospitalOutbound)) { continue; }
            if (b == from) { chosen = b; break; }
            if (from < 0) { continue; }
            TravelTime cost = Cost(from, b, citizen);
            if (cost.IsImpassable || !_world.Rules.Trips.WithinBudget(cost) || cost.Raw >= best) { continue; }
            chosen = b; best = cost.Raw;
        }
        State.NextAt[row] = tick + new Ticks((ulong)Rules.Interval);
        if (chosen >= 0)
        {
            SetProvider(row, _world.Buildings.Rows.At(chosen));
            if (chosen == from)
            {
                SetStage(row, VisitStage.Inpatient, citizen, tick);
                _world.SetCitizenActivity(citizen, CitizenActivity.InHospital);
                Trace(row, CareEventKind.Admitted, tick);
            }
            else
            {
                SetStage(row, VisitStage.HospitalOutbound, citizen, tick);
                Travel(row, citizen, from, chosen, TripPurpose.Care, tick);
            }
            return;
        }
        if (State.Reason[row] != (byte)CareEventKind.NoBed) { Trace(row, CareEventKind.NoBed, tick); }
        if (Home(row, out int home) && from >= 0 && from != home)
        {
            Return(row, citizen, tick);
        }
        else { _world.SetCitizenActivity(citizen, CitizenActivity.AtHome); }
    }

    private void Return(int row, int citizen, Ticks tick, bool alreadyPoppedRoutine = false)
    {
        SetStage(row, VisitStage.Returning, citizen, tick, alreadyPoppedRoutine);
        State.NextAt[row] = tick + new Ticks((ulong)(_world.Rules.School.Runs ? _world.Rules.School.RetryTicks
            : Rules.Runs ? Rules.Interval : Ticks.PerDay));
        if (!Home(row, out int home)) { return; }
        if (!_world.Buildings.Rows.TryResolve(State.Place[row], out int from))
        { Trace(row, CareEventKind.FacilityLost, tick); Finish(row, citizen, tick); return; }
        if (from == home) { Finish(row, citizen, tick); return; }
        Travel(row, citizen, from, home, State.SchoolDay[row] >= 0 ? TripPurpose.School : TripPurpose.Care, tick);
    }

    private void Finish(int row, int citizen, Ticks tick)
    {
        bool bed = Rules.Runs && State.AdmissionWanted[row] != 0 && NeedsBed(citizen);
        if (!bed) { State.AdmissionWanted[row] = 0; }
        SetStage(row, bed ? VisitStage.AwaitingBed : VisitStage.None, citizen, tick);
        _world.SetCitizenActivity(citizen, CitizenActivity.AtHome);
        if (Home(row, out int home)) { State.Place[row] = _world.Buildings.Rows.At(home); }
        Trace(row, CareEventKind.Returned, tick);
        if (!bed) { _commutes.Resume(citizen, tick); }
    }

    private void Travel(int row, int citizen, int from, int to, TripPurpose purpose, Ticks tick)
    {
        State.Place[row] = _world.Buildings.Rows.At(from); State.Destination[row] = _world.Buildings.Rows.At(to);
        _world.SetCitizenActivity(citizen, CitizenActivity.ServiceTravelling);
        _world.Citizens.LastTripFate[citizen] = (byte)TripFate.InFlight;
        _trips.Start(citizen, from, to, _world.ModeOf(citizen), purpose, tick);
    }
    // Capped at the Commute Budget: every caller refuses a cost above it exactly as it refuses no route.
    private TravelTime Cost(int from, int to, int citizen) => _world.Router.Cost(_world.ModeOf(citizen),
        _world.AccessPoint(from, _world.ModeOf(citizen)), _world.AccessPoint(to, _world.ModeOf(citizen)),
        _world.Rules.Trips.CrossingCost, _world.Rules.Trips.CommuteBudget, RouteWork);
    private bool Usable(int b, Need need) => b >= 0 && _world.Buildings.Rows.IsLive(b)
        && !_world.Buildings.IsAbandoned(b) && _world.Rules.ServedBy(_world.Buildings.Kind[b]) == need;

    public int Beds(int b) => !Usable(b, Need.Health) || !Rules.Runs ? 0 : (int)IntegerMath.FloorDiv(
        IntegerMath.FloorDiv((long)_world.FloorTilesOf(b) * _world.Rules.Kind(_world.Buildings.Kind[b]).BedPercent, 100), Rules.FloorTilesPerBed);

    public int TreatmentPlaces(int b) => !Usable(b, Need.Health) || !Rules.Runs ? 0 : (int)IntegerMath.FloorDiv(
        IntegerMath.FloorDiv((long)_world.FloorTilesOf(b) * (100 - _world.Rules.Kind(_world.Buildings.Kind[b]).BedPercent), 100), Rules.FloorTilesPerTreatment);

    public int Occupied(int building, VisitStage stage)
    {
        if (CivicOccupancy.IsTracked(stage))
        {
            return _world.CivicOccupancy.Count(building, stage);
        }

        int n = 0;
        Handle<Building> target = _world.Buildings.Rows.At(building);
        foreach (int row in _world.CivicActive.WalkOrdered())
        {
            if (State.Rows.IsLive(row) && Stage(row) == stage && State.Provider[row] == target) { n++; }
        }
        return n;
    }

    private void Schedule(Ticks tick)
    {
        int count = State.Rows.SlotCount;
        if (_order.Length < count) { _order = new int[count]; _priority = new long[count]; _oldBookings = new ulong[count]; }
        _calendar.Clear(); _calendarUsed = 0;
        int queued = 0;
        foreach (int row in _world.CivicActive.WalkOrdered())
        {
            if (!State.Rows.IsLive(row)) { continue; }
            VisitStage stage = Stage(row);
            if (stage is VisitStage.ClinicOutbound or VisitStage.Consultation or VisitStage.ConsultationQueue
                && _world.Buildings.Rows.TryResolve(State.Provider[row], out int b))
            {
                ulong start = tick.Raw;
                ulong end = stage == VisitStage.Consultation ? State.EndsAt[row].Raw
                    : Max(State.NextAt[row].Raw, tick.Raw) + Rules.VisitTicks;
                Reserve(b, start, end, tick);
            }
            if (stage is not (VisitStage.Waiting or VisitStage.Booked)
                || !_world.Citizens.Rows.TryResolve(State.Citizen[row], out int citizen)) { continue; }
            _oldBookings[row] = stage == VisitStage.Booked ? State.NextAt[row].Raw : 0;
            SetStage(row, VisitStage.Waiting, citizen, tick);
            long wait = (long)(tick.Raw + 1 - State.RequestedAt[row].Raw);
            long age = IntegerMath.FloorDiv(wait, (long)Rules.PriorityEveryDays * Ticks.PerDay);
            long priority = _world.Citizens.IllnessSeverity[citizen] + age;
            _priority[row] = priority;
            _order[queued++] = row;
        }
        Array.Sort(_order, 0, queued, this);
        for (int i = 0; i < queued; i++)
        {
            int row = _order[i];
            if (!_world.Citizens.Rows.TryResolve(State.Citizen[row], out int citizen)
                || !_world.Households.Rows.TryResolve(State.Household[row], out int hh) || !Home(row, out int home)) { continue; }
            int family = Family(hh); Discover(family, home, citizen, tick);
            ulong limit = (ulong)(_world.Citizens.IllnessSeverity[citizen] >= Rules.SeriousSeverity
                ? Rules.UrgentWaitDays : Rules.WaitDays) * Ticks.PerDay;
            int habitual = _world.Buildings.Rows.TryResolve(Families.Habitual[family], out int h) ? h : -1;
            ulong offered = habitual >= 0 ? Offer(habitual, home, citizen, tick) : ulong.MaxValue;
            int chosen = offered != ulong.MaxValue ? habitual : -1;
            int bestCost = int.MaxValue;
            if (chosen < 0 || offered - tick.Raw > limit)
            {
                long day = IntegerMath.FloorDiv((long)tick.Raw, Ticks.PerDay);
                if (habitual >= 0 && Families.LastExcessDay[family] != day)
                {
                    Families.LastExcessDay[family] = day;
                    if (Families.ExcessWaits[family] < Rules.SwitchAfterWaits) { Families.ExcessWaits[family]++; }
                }
                for (int p = Families.KnownHead[family] - 1; p >= 0; p = _world.KnownClinics.Next[p] - 1)
                {
                    if (!_world.Buildings.Rows.TryResolve(_world.KnownClinics.Building[p], out int clinic)) { continue; }
                    ulong at = Offer(clinic, home, citizen, tick);
                    if (at == ulong.MaxValue || at > offered) { continue; }
                    int cost = Cost(home, clinic, citizen).Raw;
                    if (at == offered && cost >= bestCost) { continue; }
                    offered = at; chosen = clinic; bestCost = cost;
                }
            }
            if (chosen < 0)
            {
                if (_oldBookings[row] != 0) { Trace(row, CareEventKind.Postponed, tick); }
                if (State.Reason[row] != (byte)CareEventKind.NoAppointment) { Trace(row, CareEventKind.NoAppointment, tick); }
                continue;
            }
            SetProvider(row, _world.Buildings.Rows.At(chosen));
            State.NextAt[row] = new Ticks(offered); State.EndsAt[row] = new Ticks(offered + Rules.VisitTicks);
            SetStage(row, VisitStage.Booked, citizen, tick);
            Reserve(chosen, offered, offered + Rules.VisitTicks, tick);
            if (_oldBookings[row] != offered)
                Trace(row, _oldBookings[row] > 0 && offered > _oldBookings[row] ? CareEventKind.Postponed : CareEventKind.Booked,
                    tick, (long)offered);
        }
    }

    public int Compare(int left, int right)
    {
        int urgency = _priority[right].CompareTo(_priority[left]);
        if (urgency != 0) { return urgency; }
        int waiting = State.RequestedAt[left].Raw.CompareTo(State.RequestedAt[right].Raw);
        if (waiting != 0) { return waiting; }
        int l = _world.Citizens.Rows.Resolve(State.Citizen[left]);
        int r = _world.Citizens.Rows.Resolve(State.Citizen[right]);
        return _world.Citizens.Rows.IdAt(l).CompareTo(_world.Citizens.Rows.IdAt(r));
    }

    private ulong Offer(int clinic, int home, int citizen, Ticks tick)
    {
        int capacity = TreatmentPlaces(clinic);
        if (capacity <= 0) { return ulong.MaxValue; }
        TravelTime travel = Cost(home, clinic, citizen);
        if (travel.IsImpassable || !_world.Rules.Trips.WithinBudget(travel)) { return ulong.MaxValue; }
        ulong unit = Rules.VisitTicks;
        ulong earliest = tick.Raw + travel.ToTicksFloor().Raw + 1;
        ulong first = (ulong)IntegerMath.CeilDiv((long)earliest, (long)unit) * unit;
        ulong end = tick.Raw + (ulong)Rules.BookingDays * Ticks.PerDay;
        int calendar = Calendar(clinic);
        WeeklyHours hours = _world.Rules.Kind(_world.Buildings.Kind[clinic]).CareHours;
        ulong origin = (ulong)IntegerMath.FloorDiv((long)tick.Raw, (long)unit);
        for (ulong at = first; at + unit <= end; at += unit)
        {
            int index = (int)((ulong)IntegerMath.FloorDiv((long)at, (long)unit) - origin);
            if (index >= CalendarLength) { break; }
            if (_calendarSlots[calendar + index] < capacity && hours.IsOpen(new Ticks(at)) && hours.IsOpen(new Ticks(at + unit - 1))) { return at; }
        }
        return ulong.MaxValue;
    }

    private int CalendarLength => (int)IntegerMath.CeilDiv((long)Rules.BookingDays * Ticks.PerDay, (long)Rules.VisitTicks) + 2;

    private int Calendar(int clinic)
    {
        if (!_calendar.TryGetValue(clinic, out int offset))
        {
            offset = _calendarUsed; _calendarUsed += CalendarLength;
            if (_calendarSlots.Length < _calendarUsed)
                Array.Resize(ref _calendarSlots, _calendarUsed * 2);
            _calendarSlots.AsSpan(offset, CalendarLength).Clear();
            _calendar[clinic] = offset;
        }
        return offset;
    }

    private void Reserve(int clinic, ulong from, ulong until, Ticks tick)
    {
        int offset = Calendar(clinic);
        long unit = (long)Rules.VisitTicks;
        long origin = IntegerMath.FloorDiv((long)tick.Raw, unit);
        int first = (int)(IntegerMath.FloorDiv((long)from, unit) - origin);
        int last = (int)(IntegerMath.CeilDiv((long)until, unit) - origin);
        if (first < 0) { first = 0; }
        if (last > CalendarLength) { last = CalendarLength; }
        for (int i = first; i < last; i++) { _calendarSlots[offset + i]++; }
    }

    private void Discover(int family, int home, int citizen, Ticks tick)
    {
        int count = 0; int previous = -1;
        KnownClinicTable known = _world.KnownClinics;
        for (int p = Families.KnownHead[family] - 1; p >= 0;)
        {
            int next = known.Next[p] - 1;
            bool reachable = _world.Buildings.Rows.TryResolve(known.Building[p], out int b) && Usable(b, Need.Health);
            if (reachable)
            {
                TravelTime cost = Cost(home, b, citizen);
                reachable = !cost.IsImpassable && _world.Rules.Trips.WithinBudget(cost);
            }
            if (!reachable || count >= Rules.KnownClinics)
            {
                if (previous < 0) { Families.KnownHead[family] = next + 1; } else { known.Next[previous] = next + 1; }
                known.Rows.Free(known.Rows.At(p));
            }
            else { count++; previous = p; }
            p = next;
        }
        if (!_world.Buildings.Rows.TryResolve(Families.Habitual[family], out int habitual) || !Usable(habitual, Need.Health))
            Families.Habitual[family] = default;
        if (count >= Rules.KnownClinics) { return; }
        int total = _world.Buildings.Rows.SlotCount;
        if (total == 0) { return; }
        int offset = (int)(Randomness.Draw(_world.Key, Families.Rows.IdAt(family), tick, PurposeTag.ClinicDiscovery) % (ulong)total);
        for (int attempt = 0; attempt < total && attempt < Rules.SearchCandidates && count < Rules.KnownClinics; attempt++)
        {
            int b = (offset + attempt) % total;
            if (!Usable(b, Need.Health)) { continue; }
            bool exists = false;
            for (int p = Families.KnownHead[family] - 1; p >= 0; p = known.Next[p] - 1)
                if (known.Building[p] == _world.Buildings.Rows.At(b)) { exists = true; break; }
            if (exists) { continue; }
            TravelTime cost = Cost(home, b, citizen);
            if (cost.IsImpassable || !_world.Rules.Trips.WithinBudget(cost)) { continue; }
            int row = known.Rows.Resolve(known.Rows.Allocate());
            known.Building[row] = _world.Buildings.Rows.At(b);
            known.Next[row] = Families.KnownHead[family]; Families.KnownHead[family] = row + 1; count++;
        }
    }

    private void CleanFamilies()
    {
        int count = _world.PendingFamilyCareRetire.DrainOrdered(
            Families.RetirePrev, Families.RetireNext, ref _familyRetireScratch);
        for (int i = 0; i < count; i++)
        {
            int f = _familyRetireScratch[i];
            if (!Families.Rows.IsLive(f) || _world.Households.Rows.TryResolve(Families.Household[f], out _)) { continue; }
            for (int p = Families.KnownHead[f] - 1; p >= 0;)
            {
                int next = _world.KnownClinics.Next[p] - 1;
                _world.KnownClinics.Rows.Free(_world.KnownClinics.Rows.At(p)); p = next;
            }
            Families.Rows.Free(Families.Rows.At(f));
        }
    }

    private void MissWork(int row, int citizen, Ticks tick)
    {
        if (!WorkSchedule.OnDuty(_world, citizen, tick)) { return; }
        CitizenActivity activity = (CitizenActivity)_world.Citizens.Activity[citizen];
        if (activity == CitizenActivity.AtWork && !TooIllToWork(_world, citizen)) { return; }
        if (!TooIllToWork(_world, citizen) && Stage(row) is not (VisitStage.Consultation or VisitStage.ClinicOutbound
            or VisitStage.ConsultationQueue or VisitStage.HospitalOutbound or VisitStage.Inpatient or VisitStage.AwaitingBed or VisitStage.Returning)) { return; }
        if (State.MissedTicks[row] < long.MaxValue) { State.MissedTicks[row]++; }
        int stats = DailyStats(tick);
        _world.CareDays.MissedTicks[stats] = Add(_world.CareDays.MissedTicks[stats], 1);
        if (_world.Businesses.Rows.TryResolve(_world.Citizens.Workplace[citizen], out int work))
        {
            BusinessKindDefinition trade = _world.Rules.BusinessKind(_world.Businesses.Kind[work]);
            long length = (long)_world.Rules.Jobs.ShiftLengthOf(_world.Key, _world.Citizens.Rows.IdAt(citizen)).Raw;
            if (length > 0)
            {
                long scaled = State.LostRemainder[row] + trade.WagePerDay;
                long lost = IntegerMath.FloorDiv(scaled, length);
                State.LostRemainder[row] = scaled % length;
                State.LostWages[row] = Add(State.LostWages[row], lost);
                _world.CareDays.LostWages[stats] = Add(_world.CareDays.LostWages[stats], lost);
            }
        }
        long day = IntegerMath.FloorDiv((long)tick.Raw, Ticks.PerDay);
        if (State.LastMissedDay[row] != day)
        { State.LastMissedDay[row] = day; Trace(row, CareEventKind.MissedWork, tick, State.LostWages[row]); }
    }

    private void Trace(int row, CareEventKind kind, Ticks tick, long value = 0)
    {
        EventObserved?.Invoke(kind);
        State.Reason[row] = (byte)kind;
        if (Rules.Runs && kind is CareEventKind.DiedAwaitingBed or CareEventKind.Died)
        {
            int stats = DailyStats(tick);
            _world.CareDays.Deaths[stats]++;
            if (kind == CareEventKind.DiedAwaitingBed) { _world.CareDays.DeathsAwaitingBed[stats]++; }
        }
        CareHistoryTable history = _world.CareHistory;
        int cap = Rules.Runs ? Rules.HistoryKeeps : _world.Rules.School.HistoryKeeps;
        if (cap <= 0) { return; }
        while (history.Rows.LiveCount >= cap)
        {
            int oldest = _world.CareHistoryFifo.PopFront(history.FifoPrev, history.FifoNext);
            if (oldest == Rows.NoSlot) { break; }
            if (!history.Rows.IsLive(oldest)) { continue; }
            history.Rows.Free(history.Rows.At(oldest));
        }
        int e = history.Rows.Resolve(history.Rows.Allocate());
        _world.CareHistoryFifo.Add(e, history.FifoPrev, history.FifoNext);
        history.Tick[e] = tick; history.Event[e] = (byte)kind; history.Value[e] = value;
        if (_world.Citizens.Rows.TryResolve(State.Citizen[row], out int c))
        { history.CitizenId[e] = _world.Citizens.Rows.IdAt(c); history.Severity[e] = _world.Citizens.IllnessSeverity[c]; }
        if (_world.Households.Rows.TryResolve(State.Household[row], out int h)) { history.HouseholdId[e] = _world.Households.Rows.IdAt(h); }
        if (_world.Buildings.Rows.TryResolve(State.Provider[row], out int b)) { history.BuildingId[e] = _world.Buildings.Rows.IdAt(b); }
    }

    public CareReading Read()
    {
        int sick = 0, serious = 0, waiting = 0, booked = 0, treating = 0, bedWait = 0, inpatient = 0, beds = 0, places = 0, deaths = 0;
        long missed = 0, lost = 0;
        for (int c = 0; c < _world.Citizens.Rows.SlotCount; c++)
        {
            if (!_world.Citizens.Rows.IsLive(c)) { continue; }
            int severity = _world.Citizens.IllnessSeverity[c];
            if (severity > 0) { sick++; }
            if (Rules.Runs && severity >= Rules.SeriousSeverity) { serious++; }
        }
        for (int r = 0; r < State.Rows.SlotCount; r++)
        {
            if (!State.Rows.IsLive(r)) { continue; }
            switch (Stage(r))
            {
                case VisitStage.Waiting: waiting++; break;
                case VisitStage.Booked: booked++; break;
                case VisitStage.Consultation: case VisitStage.ConsultationQueue: treating++; break;
                case VisitStage.AwaitingBed: bedWait++; break;
                case VisitStage.Inpatient: inpatient++; break;
            }

        }
        for (int b = 0; b < _world.Buildings.Rows.SlotCount; b++)
        { if (_world.Buildings.Rows.IsLive(b)) { beds += Beds(b); places += TreatmentPlaces(b); } }
        for (int d = 0; d < _world.CareDays.Rows.SlotCount; d++)
            if (_world.CareDays.Rows.IsLive(d))
            {
                deaths += _world.CareDays.DeathsAwaitingBed[d];
                missed = Add(missed, _world.CareDays.MissedTicks[d]); lost = Add(lost, _world.CareDays.LostWages[d]);
            }
        return new(sick, serious, waiting, booked, treating, bedWait, inpatient, beds, places, deaths, missed, lost);
    }

    private int DailyStats(Ticks tick)
    {
        long day = IntegerMath.FloorDiv((long)tick.Raw, Ticks.PerDay);
        if (_statsDay == day && _statsWindow == Rules.ReportDays && _world.CareDays.Rows.IsLive(_statsRow)) { return _statsRow; }
        _statsDay = day; _statsRow = -1; _statsWindow = Rules.ReportDays;
        var stats = _world.CareDays;
        for (int r = 0; r < stats.Rows.SlotCount; r++)
        {
            if (!stats.Rows.IsLive(r)) { continue; }
            if (stats.Day[r] <= day - Rules.ReportDays) { stats.Rows.Free(stats.Rows.At(r)); }
            else if (stats.Day[r] == day) { _statsRow = r; }
        }
        if (_statsRow < 0)
        { _statsRow = stats.Rows.Resolve(stats.Rows.Allocate()); stats.Day[_statsRow] = day; }
        return _statsRow;
    }

    private static long Add(long a, long b) => b > long.MaxValue - a ? long.MaxValue : a + b;
    private static ulong Max(ulong a, ulong b) => a > b ? a : b;
}
