using Borough.Core.Arithmetic;
using Borough.Core.Determinism;
using Borough.Core.Entities;
using Borough.Core.Movement;
using Borough.Core.Quantities;
using Borough.Core.Space;
using Borough.Core.Tables;

namespace Borough.Core.Rules;

public readonly record struct ShoppingReading(int Outings, int Searches, int Purchases, long Bought, long Delivered, long Lost);

public sealed class ShoppingEngine
{
    private readonly World _world;
    private readonly TripEngine _trips;
    private readonly CommuteEngine _commutes;
    private ulong[] _order = [];
    private int[] _active = [];
    private int[] _retireScratch = new int[64];

    // Per good: a summed-area table of the Cells holding a Building with a tenant that stocks it,
    // keyed by World.SellerTopologyVersion so it rebuilds only when seller topology changes.
    private int[][] _sellers = [];
    private ulong[] _sellersVersion = [];
    private ShoppingReading _reading;
    public ShoppingWork? Work { get; set; }
    public ShoppingReading Last => _reading;
    private ShoppingTable State => _world.Shopping;
    private KnownShopTable Known => _world.KnownShops;

    public ShoppingEngine(World world, TripEngine trips, CommuteEngine commutes)
    {
        _world = world;
        _trips = trips;
        _commutes = commutes;
    }

    public static bool IsReplenishment(World world, int instance)
    {
        if (!world.Rules.Shopping.Runs || !world.Households.Rows.TryResolve(world.RuleInstances.Household[instance], out _))
        { return false; }
        foreach (Term term in world.Rules.Inputs(world.RuleInstances.Rule[instance]))
        { if (term.Bin.Scope == Scope.Pool) { return true; } }
        return false;
    }

    public void Step(Ticks tick)
    {
        _reading = default;

        int retiredCount = _world.PendingShoppingRetire.DrainOrdered(
            State.RetirePrev, State.RetireNext, ref _retireScratch);
        for (int i = 0; i < retiredCount; i++)
        {
            int row = _retireScratch[i];
            if (State.Rows.IsLive(row) && !_world.Households.Rows.TryResolve(State.Household[row], out _))
            {
                Retire(row);
            }
        }

        int activeCount = _world.ShoppingActive.Count;
        if (_active.Length < activeCount)
        {
            int size = _active.Length == 0 ? 64 : _active.Length;
            while (size < activeCount) { size = checked(size * 2); }
            _active = new int[size];
            _order = new ulong[size];
        }

        int active = 0;
        foreach (int row in _world.ShoppingActive.WalkOrdered())
        {
            if (!State.Rows.IsLive(row) || State.Stage[row] == 0) { continue; }
            _active[active] = row;
            _order[active++] = Randomness.Draw(_world.Key, State.Rows.IdAt(row), tick, PurposeTag.ShoppingSettleOrder);
        }

        _order.AsSpan(0, active).Sort(_active.AsSpan(0, active));
        for (int i = 0; i < active; i++) { Continue(_active[i], tick); }
        if (!_world.Rules.Shopping.Runs) { return; }
        int interval = _world.Rules.Shopping.Interval;
        for (int hh = (int)(tick.Raw % (ulong)interval); hh < _world.Households.Rows.SlotCount; hh += interval)
        {
            if (!_world.Households.Rows.IsLive(hh)
                || !_world.Buildings.Rows.TryResolve(_world.Households.Dwelling[hh], out int home)) { continue; }
            int row = _world.Households.ShoppingRow[hh] - 1;
            if (row < 0)
            {
                row = State.Rows.Resolve(State.Rows.Allocate());
                State.Household[row] = _world.Households.Rows.At(hh);
                _world.Households.ShoppingRow[hh] = row + 1;
            }
            if (State.Stage[row] != 0 || tick < State.NextAt[row]) { continue; }
            Consider(row, hh, home, tick);
        }
    }

    private void SetStage(int row, byte stage)
    {
        byte previous = State.Stage[row];
        State.Stage[row] = stage;
        if (previous == 0 && stage != 0)
        {
            _world.ShoppingActive.Add(row);
        }
        else if (previous != 0 && stage == 0)
        {
            _world.ShoppingActive.Remove(row);
        }
    }

    private void Consider(int row, int hh, int home, Ticks tick)
    {
        if (Work is { } work) { work.Considered++; }
        ShoppingRuleset rules = _world.Rules.Shopping;
        int chosen = -1;
        long chosenDaily = 0;
        long chosenLevel = 0;
        foreach (int instance in _world.BuildingRules.Walk(home))
        {
            if (_world.RuleInstances.Household[instance] != State.Household[row] || !IsReplenishment(_world, instance)) { continue; }
            RuleId rule = _world.RuleInstances.Rule[instance];
            ResourceId good = _world.Rules.Inputs(rule)[0].Bin.Resource;
            int bin = _world.FindLocalBin(instance, good);
            long daily = DailyUse(hh, home, good);
            if (bin < 0 || daily <= 0) { continue; }
            long level = _world.Bins.LevelAt(bin);
            if (level >= daily * rules.LowDays || level >= _world.Bins.CapacityAt(bin)) { continue; }
            if (chosen >= 0 && level * chosenDaily >= chosenLevel * daily) { continue; }
            chosen = bin; chosenDaily = daily; chosenLevel = level;
        }
        if (chosen < 0) { State.UnservedSince[row] = default; return; }
        State.Good[row] = _world.Bins.Resource[chosen];
        if (State.UnservedSince[row].Raw == 0) { State.UnservedSince[row] = tick + new Ticks(1); }
        bool severe = _world.Households.Sustenance[hh] <= rules.SevereNeed;
        int citizen = -1;
        foreach (int member in _world.Members.Walk(hh))
        {
            if ((_world.Rules.DeclaresLifeStages && _world.Citizens.Age[member] == 0)
                || CivicEngine.TooIllToWork(_world, member)
                || (CitizenActivity)_world.Citizens.Activity[member] != CitizenActivity.AtHome) { continue; }
            if (!severe && WorkSchedule.OnDuty(_world, member, tick)) { continue; }
            citizen = member; break;
        }
        if (citizen < 0) { return; }
        State.Good[row] = _world.Bins.Resource[chosen];
        long target = chosenDaily * rules.TargetDays;
        target = Min(target, _world.Bins.CapacityAt(chosen));
        State.Wanted[row] = target - chosenLevel;
        State.Severe[row] = severe ? (byte)1 : (byte)0;
        State.Citizen[row] = _world.Citizens.Rows.At(citizen);
        Discover(row, home, citizen, tick);
        int provider = Choose(row, tick, -1);
        if (provider < 0)
        {
            Failure(row, State.ProviderHead[row] == 0 ? ShoppingFailure.NoKnownShop : ShoppingFailure.Closed);
            CountFailure(row);
            State.NextAt[row] = tick + new Ticks((ulong)rules.RetryTicks);
            return;
        }
        int shop = _world.Businesses.Rows.Resolve(Known.Business[provider]);
        int building = _world.Buildings.Rows.Resolve(_world.Businesses.Building[shop]);
        TravelTime cost = Cost(home, building, citizen);
        if (cost.IsImpassable || !_world.Rules.Trips.WithinBudget(cost))
        { Failure(row, ShoppingFailure.Unreachable); CountFailure(row); AdvanceCursor(row, provider); return; }
        if (!severe && !HasTime(citizen, tick, cost)) { return; }
        State.Attempts[row] = 1;
        State.Seller[row] = Known.Business[provider];
        State.Cursor[row] = provider + 1;
        State.Place[row] = _world.Buildings.Rows.At(home);
        SetStage(row, 1);
        _reading = _reading with { Outings = _reading.Outings + 1 };
        Travel(row, home, building, tick);
    }

    private long DailyUse(int hh, int home, ResourceId good)
    {
        long daily = 0;
        foreach (int instance in _world.BuildingRules.Walk(home))
        {
            if (_world.RuleInstances.Household[instance] != _world.Households.Rows.At(hh)) { continue; }
            RuleId id = _world.RuleInstances.Rule[instance];
            RuleDefinition rule = _world.Rules.Rule(id);
            if (rule.IsTerminal || rule.Rate == 0 || IsReplenishment(_world, instance)) { continue; }
            long net = 0;
            foreach (Term term in _world.Rules.Inputs(id))
            { if (term.Bin.Scope == Scope.Local && term.Bin.Resource == good) { net += term.Amount; } }
            foreach (Term term in _world.Rules.Outputs(id))
            { if (term.Bin.Scope == Scope.Local && term.Bin.Resource == good) { net -= term.Amount; } }
            if (net > 0) { daily += IntegerMath.CeilDiv(net * rule.Apply.Min * Ticks.PerDay, rule.Rate); }
        }
        return daily;
    }

    private bool HasTime(int citizen, Ticks tick, TravelTime cost)
    {
        if (!_world.Businesses.Rows.TryResolve(_world.Citizens.Workplace[citizen], out _)) { return true; }
        if (!CommuteRoster.TryPhasesOf(_world.Citizens, _world.Buildings, _world.Businesses, _world.Rules,
                _world.Key, citizen, out int departure, out _)) { return true; }
        ulong phase = tick.Raw % Ticks.PerDay;
        ulong until = ((ulong)departure + Ticks.PerDay - phase) % Ticks.PerDay;
        Ticks next = tick + new Ticks(until);
        return !WorkSchedule.DepartsToday(_world, citizen, next) || until > cost.ToTicksFloor().Raw * 2 + 2;
    }

    private void Discover(int row, int home, int citizen, Ticks tick)
    {
        int previous = -1;
        int count = 0;
        for (int p = State.ProviderHead[row] - 1; p >= 0;)
        {
            int next = Known.Next[p] - 1;
            if (!_world.Businesses.Rows.TryResolve(Known.Business[p], out _)
                || count >= _world.Rules.Shopping.KnownShops)
            {
                if (previous < 0) { State.ProviderHead[row] = next + 1; } else { Known.Next[previous] = next + 1; }
                if (State.Cursor[row] == p + 1) { State.Cursor[row] = 0; }
                Known.Rows.Free(Known.Rows.At(p));
            }
            else { count++; previous = p; }
            p = next;
        }
        // A full list that repeatedly failed makes room for one newly heard-of shop.
        if (count >= _world.Rules.Shopping.KnownShops && State.Failed[row] >= count && previous >= 0)
        {
            int head = State.ProviderHead[row] - 1;
            State.ProviderHead[row] = Known.Next[head];
            if (State.Cursor[row] == head + 1) { State.Cursor[row] = 0; }
            Known.Rows.Free(Known.Rows.At(head)); count--;
        }
        if (count >= _world.Rules.Shopping.KnownShops || !_world.Lots.Rows.TryResolve(_world.Buildings.Lot[home], out int lot)) { return; }
        Cells radius = EmploymentEngine.Radius(_world.Rules.Trips.CommuteBudget, _world.Rules.Roads.WalkSpeed);
        CellRect box = CellRect.At(CellGrid.ToCells(_world.Lots.East[lot]), CellGrid.ToCells(_world.Lots.North[lot])).Dilate(radius).Clamp();
        int buildings = _world.BuildingsInCells.CountIn(box, Work?.Selection);
        if (buildings == 0 || !AnySeller(box, State.Good[row])) { return; }
        ShoppingWork? work = Work;
        if (work is not null) { work.DiscoveryCalls++; }
        int added = 0;
        for (int attempt = 0; attempt < _world.Rules.Shopping.SearchCandidates && count < _world.Rules.Shopping.KnownShops; attempt++)
        {
            ulong entity = Randomness.Mix(State.Rows.IdAt(row) ^ ((ulong)(uint)attempt << 32));
            ulong draw = Randomness.Draw(_world.Key, entity, tick, PurposeTag.ShoppingDiscovery);
            int building = _world.BuildingsInCells.NthIn(box, _world.Buildings, (int)(draw % (ulong)buildings), Work?.Selection);
            if (work is not null) { work.Draws++; }
            if (building < 0) { continue; }
            int tenants = 0;
            foreach (int _ in _world.BuildingBusinesses.Walk(building)) { tenants++; }
            if (tenants == 0) { if (work is not null) { work.DrawsWithoutBusiness++; } continue; }

            // The walk starts at a drawn tenant, so every unit of a shared building can be found.
            int first = (int)((draw >> 32) % (ulong)tenants);
            for (int step = 0; step < tenants && count < _world.Rules.Shopping.KnownShops; step++)
            {
                int business = Tenant(building, (first + step) % tenants);
                if (work is not null) { work.BusinessesChecked++; }
                if (StockBin(business, State.Good[row]) < 0)
                { if (work is not null) { work.NoSaleBin++; } continue; }
                if (Knows(row, business))
                { if (work is not null) { work.AlreadyKnown++; } continue; }
                TravelTime cost = Cost(home, building, citizen);
                if (cost.IsImpassable || !_world.Rules.Trips.WithinBudget(cost))
                { if (work is not null) { work.DiscoveryRouteRejected++; } continue; }
                int entry = Known.Rows.Resolve(Known.Rows.Allocate());
                Known.Business[entry] = _world.Businesses.Rows.At(business);
                if (count == 0) { State.ProviderHead[row] = entry + 1; }
                else
                {
                    int tail = State.ProviderHead[row] - 1;
                    while (Known.Next[tail] != 0) { tail = Known.Next[tail] - 1; }
                    Known.Next[tail] = entry + 1;
                }
                count++;
                added++;
                if (work is not null) { work.ProvidersAdded++; }
            }
        }
        if (added == 0 && work is not null) { work.DiscoveryWithoutAddition++; }
    }

    // Every draw over a box with no stocking tenant fails, and draws change no state, so skipping
    // them leaves the world as it was. A Building is filed under its Lot's address Cell, as
    // BuildingResidency files it, so this box matches the one the draws sample.
    private bool AnySeller(CellRect box, ResourceId good)
    {
        const int Stride = CellGrid.WorldCells + 1;
        if (_sellersVersion.Length <= good.Raw)
        {
            Array.Resize(ref _sellers, good.Raw + 1);
            Array.Resize(ref _sellersVersion, good.Raw + 1);
        }
        int[] table = _sellers[good.Raw] ??= new int[Stride * Stride];
        ulong version = _world.SellerTopologyVersion;
        if (_sellersVersion[good.Raw] != version)
        {
            _sellersVersion[good.Raw] = version;
            Array.Clear(table);
            for (int business = 0; business < _world.Businesses.Rows.SlotCount; business++)
            {
                if (StockBin(business, good) < 0
                    || !_world.Buildings.Rows.TryResolve(_world.Businesses.Building[business], out int building)
                    || !_world.Lots.Rows.TryResolve(_world.Buildings.Lot[building], out int lot)) { continue; }
                Cells east = CellGrid.ToCells(_world.Lots.East[lot]), north = CellGrid.ToCells(_world.Lots.North[lot]);
                if (!CellGrid.Contains(east, north)) { continue; }
                table[(north.Raw + 1) * Stride + east.Raw + 1]++;
            }
            for (int n = 1; n < Stride; n++)
            {
                for (int e = 1; e < Stride; e++)
                {
                    table[n * Stride + e] += table[(n - 1) * Stride + e] + table[n * Stride + e - 1]
                        - table[(n - 1) * Stride + e - 1];
                }
            }
        }
        int e0 = box.East.Raw, e1 = box.EastEnd.Raw, n0 = box.North.Raw, n1 = box.NorthEnd.Raw;
        return table[n1 * Stride + e1] - table[n0 * Stride + e1] - table[n1 * Stride + e0] + table[n0 * Stride + e0] > 0;
    }

    private int Tenant(int building, int ordinal)
    {
        foreach (int business in _world.BuildingBusinesses.Walk(building))
        {
            if (ordinal-- == 0) { return business; }
        }

        throw new InvalidOperationException($"building {building} has fewer tenants than it counted.");
    }

    private bool Knows(int row, int business)
    {
        for (int p = State.ProviderHead[row] - 1; p >= 0; p = Known.Next[p] - 1)
        { if (Known.Business[p] == _world.Businesses.Rows.At(business)) { return true; } }
        return false;
    }

    private int Choose(int row, Ticks tick, int excluded)
    {
        int head = State.ProviderHead[row] - 1;
        int start = State.Cursor[row] > 0 ? State.Cursor[row] - 1 : head;
        if (start < 0) { return -1; }
        int p = start;
        do
        {
            if (_world.Businesses.Rows.TryResolve(Known.Business[p], out int business) && business != excluded
                && _world.Rules.DeclaresBusiness(_world.Businesses.Kind[business])
                && _world.Rules.BusinessKind(_world.Businesses.Kind[business]).ShopHours.IsOpen(tick)
                && StockBin(business, State.Good[row]) >= 0
                && _world.Buildings.Rows.TryResolve(_world.Businesses.Building[business], out _)) { return p; }
            p = Known.Next[p] != 0 ? Known.Next[p] - 1 : head;
        } while (p >= 0 && p != start);
        return -1;
    }

    private void Continue(int row, Ticks tick)
    {
        if (!_world.Citizens.Rows.TryResolve(State.Citizen[row], out int citizen))
        {
            _reading = _reading with { Lost = _reading.Lost + State.Cargo[row] };
            State.Cargo[row] = 0; SetStage(row, 0);
            Failure(row, ShoppingFailure.LostCargo); return;
        }
        if ((CitizenActivity)_world.Citizens.Activity[citizen] == CitizenActivity.ShoppingTravelling) { return; }
        if (tick < State.NextAt[row]) { return; }
        int hh = _world.Households.Rows.Resolve(State.Household[row]);
        bool arrived = (TripFate)_world.Citizens.LastTripFate[citizen] == TripFate.Completed;
        if (State.Stage[row] == 1)
        {
            int business = _world.Businesses.Rows.TryResolve(State.Seller[row], out int b) ? b : -1;
            if (arrived) { State.Place[row] = State.Destination[row]; }
            if (arrived && business >= 0 && _world.Buildings.Rows.TryResolve(_world.Businesses.Building[business], out int shop))
            {
                State.Place[row] = _world.Buildings.Rows.At(shop);
                Purchase(row, hh, business, tick);
            }
            else { Failure(row, ShoppingFailure.Unreachable); }
            if (State.Cargo[row] == 0 && State.Severe[row] != 0 && State.Attempts[row] < 2)
            {
                int next = Choose(row, tick, business);
                if (next >= 0 && _world.Buildings.Rows.TryResolve(State.Place[row], out int from))
                {
                    int seller = _world.Businesses.Rows.Resolve(Known.Business[next]);
                    int to = _world.Buildings.Rows.Resolve(_world.Businesses.Building[seller]);
                    State.Attempts[row]++;
                    State.Cursor[row] = next + 1;
                    State.Seller[row] = Known.Business[next];
                    Travel(row, from, to, tick); return;
                }
            }
            if (State.Cargo[row] == 0) { CountFailure(row); AdvanceCursor(row, State.Cursor[row] - 1); }
            SetStage(row, 3);
        }
        else if (State.Stage[row] == 2)
        {
            if (arrived) { State.Place[row] = State.Destination[row]; SetStage(row, 4); }
            else
            {
                Failure(row, ShoppingFailure.Unreachable); SetStage(row, 3);
                State.NextAt[row] = tick + new Ticks((ulong)RetryTicks()); return;
            }
        }
        if (!_world.Buildings.Rows.TryResolve(_world.Households.Dwelling[hh], out int home))
        { State.NextAt[row] = tick + new Ticks((ulong)RetryTicks()); return; }
        if (State.Stage[row] == 4)
        {
            // If the Household moved during the return, carry on to its new home.
            if (State.Place[row] != _world.Buildings.Rows.At(home)) { SetStage(row, 3); }
            else
            {
                int bin = OwnerBin(_world.Households.BinHead[hh], State.Good[row]);
                if (State.Cargo[row] > 0 && bin < 0)
                {
                    _reading = _reading with { Lost = _reading.Lost + State.Cargo[row] };
                    State.Cargo[row] = 0; Failure(row, ShoppingFailure.LostCargo);
                }
                if (State.Cargo[row] > 0 && bin >= 0)
                {
                    long amount = Min(State.Cargo[row], _world.Bins.CapacityAt(bin) - _world.Bins.LevelAt(bin));
                    if (amount > 0)
                    {
                        _world.Deposit(_world.Bins.Rows.At(bin), amount, tick);
                        State.Cargo[row] -= amount;
                        _reading = _reading with { Delivered = _reading.Delivered + amount };
                    }
                }
                if (State.Cargo[row] > 0) { State.NextAt[row] = tick + new Ticks((ulong)RetryTicks()); return; }
                SetStage(row, 0);
                State.NextAt[row] = tick + new Ticks((ulong)RetryTicks());
                _world.SetCitizenActivity(citizen, CitizenActivity.AtHome);
                _commutes.Resume(citizen, tick); return;
            }
        }
        if (State.Stage[row] == 3 && !_world.Buildings.Rows.TryResolve(State.Place[row], out _))
        {
            _reading = _reading with { Lost = _reading.Lost + State.Cargo[row] };
            State.Cargo[row] = 0; SetStage(row, 0);
            Failure(row, ShoppingFailure.LostCargo);
            State.NextAt[row] = tick + new Ticks((ulong)RetryTicks());
            _world.RecordTripFate(citizen, TripFate.Stranded);
            _world.SetCitizenActivity(citizen, CitizenActivity.AtHome);
            return;
        }
        if (State.Stage[row] == 3 && _world.Buildings.Rows.TryResolve(State.Place[row], out int place))
        {
            SetStage(row, 2);
            State.Destination[row] = _world.Buildings.Rows.At(home);
            Travel(row, place, home, tick);
        }
    }

    private void Purchase(int row, int hh, int business, Ticks tick)
    {
        if (!_world.Rules.BusinessKind(_world.Businesses.Kind[business]).ShopHours.IsOpen(tick))
        { Failure(row, ShoppingFailure.Closed); return; }
        int bin = StockBin(business, State.Good[row]);
        if (bin < 0 || _world.Bins.LevelAt(bin) == 0) { Failure(row, ShoppingFailure.Empty); return; }
        int market = _world.Markets.MarketOf(_world, bin);
        if (market < 0 || !_world.Bins.Rows.TryResolve(_world.Households.Balance[hh], out int purse)
            || !_world.Bins.Rows.TryResolve(_world.Businesses.Balance[business], out int till))
        { Failure(row, ShoppingFailure.Unaffordable); return; }
        long price = _world.DistrictPools.Price[market].Raw;
        long amount = Min(State.Wanted[row], _world.Bins.LevelAt(bin));
        if (price > 0)
        {
            amount = Min(amount, IntegerMath.FloorDiv(_world.Bins.LevelAt(purse), price));
            amount = Min(amount, IntegerMath.FloorDiv(_world.Bins.CapacityAt(till) - _world.Bins.LevelAt(till), price));
        }
        if (amount <= 0) { Failure(row, ShoppingFailure.Unaffordable); return; }

        // plans/0072 D15: a sale is recognised where the Goods are DELIVERED, which is here -- the
        // Household takes the units away over the counter and the money crosses at the same moment.
        // The stock level is read BEFORE the withdrawal because the cost of what left is a share of
        // what was standing, and by the next line it is not standing any more (D24).
        long stock = _world.Bins.LevelAt(bin);

        _world.Withdraw(_world.Bins.Rows.At(bin), amount, tick);
        if (price > 0)
        {
            _world.Settlement.Transfer(
                _world.Bins.Rows.At(purse), _world.Bins.Rows.At(till), amount * price,
                MoneyChannel.Trade, tick);
        }

        BusinessAccounts.Deliver(_world, business, bin, amount, stock, amount * price, tick);

        // L16: a sale is income, and rent arrears are settled where income lands rather than at the
        // next Day boundary -- this one lands mid-Day, so the Day sweep would be collecting from a
        // till the trade has had hours to spend. AFTER Deliver, which is accounting and reads the
        // payment it was handed rather than the till. Returns zero where the Ruleset states no [rent].
        _world.Arrears.SettleBusiness(business, tick);

        _world.DistrictPools.Consumed[market] += amount;
        State.Cargo[row] = amount;
        State.UnservedSince[row] = default;
        State.Failed[row] = 0;
        State.Reason[row] = (byte)ShoppingFailure.None;
        State.Cursor[row] = 0;
        _reading = _reading with { Purchases = _reading.Purchases + 1, Bought = _reading.Bought + amount };
    }

    private void Travel(int row, int from, int to, Ticks tick)
    {
        int citizen = _world.Citizens.Rows.Resolve(State.Citizen[row]);
        State.NextAt[row] = tick + new Ticks(1);
        State.Destination[row] = _world.Buildings.Rows.At(to);
        _world.SetCitizenActivity(citizen, CitizenActivity.ShoppingTravelling);
        _world.Citizens.LastTripFate[citizen] = (byte)TripFate.InFlight;
        _reading = _reading with { Searches = _reading.Searches + 1 };
        if (Work is { } work) { work.Starts++; }
        _trips.Start(citizen, from, to, _world.ModeOf(citizen), TripPurpose.Shopping, tick);
    }

    private TravelTime Cost(int from, int to, int citizen)
    {
        _reading = _reading with { Searches = _reading.Searches + 1 };
        TravelMode mode = _world.ModeOf(citizen);

        // Capped at the Commute Budget: both callers refuse a cost above it exactly as they refuse no route.
        return _world.Router.Cost(mode, _world.AccessPoint(from, mode), _world.AccessPoint(to, mode),
            _world.Rules.Trips.CrossingCost, _world.Rules.Trips.CommuteBudget, Work?.Estimates);
    }

    private int StockBin(int business, ResourceId good)
    {
        if (!_world.Businesses.Rows.IsLive(business)) { return -1; }
        int bin = OwnerBin(_world.Businesses.BinHead[business], good);
        return bin >= 0 && _world.Markets.MarketOf(_world, bin) >= 0 ? bin : -1;
    }

    private int OwnerBin(Handle<Bin> head, ResourceId good)
    {
        for (Handle<Bin> at = head; _world.Bins.Rows.TryResolve(at, out int bin); at = _world.Bins.OwnerNext[bin])
        { if (_world.Bins.Resource[bin] == good) { return bin; } }
        return -1;
    }

    private void AdvanceCursor(int row, int provider)
    { State.Cursor[row] = provider >= 0 && Known.Rows.IsLive(provider) ? Known.Next[provider] : 0; }

    private void Failure(int row, ShoppingFailure reason)
    {
        if (Work is { } work)
        {
            if (reason == ShoppingFailure.NoKnownShop) { work.NoKnownShop++; }
            if (reason == ShoppingFailure.Unreachable) { work.Unreachable++; }
        }
        State.Reason[row] = (byte)reason;
    }

    private void CountFailure(int row)
    { if (State.Failed[row] < ushort.MaxValue) { State.Failed[row]++; } }

    private int RetryTicks() => _world.Rules.Shopping.Runs ? _world.Rules.Shopping.RetryTicks : Ticks.PerDay;
    private static long Min(long a, long b) => a < b ? a : b;

    private void Retire(int row)
    {
        _reading = _reading with { Lost = _reading.Lost + State.Cargo[row] };
        _world.ShoppingActive.Remove(row);
        for (int p = State.ProviderHead[row] - 1; p >= 0;)
        { int next = Known.Next[p] - 1; Known.Rows.Free(Known.Rows.At(p)); p = next; }
        State.Rows.Free(State.Rows.At(row));
    }
}
