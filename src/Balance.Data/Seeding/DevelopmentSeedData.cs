using System.Security.Cryptography;
using System.Text;
using Balance.Data.Configurations;
using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;

namespace Balance.Data.Seeding;

/// <summary>
/// The single source of all <see cref="DevelopmentSeedGraph"/> sample data. Builds a realistic,
/// fully-balanced EUR ledger anchored to "today" so time-relative views (month-to-date, the current
/// reporting period) always have data. Pure construction only — persistence and the
/// wipe/refresh lifecycle live in <see cref="DevelopmentDataSeeder"/>. See ADR-0021.
/// </summary>
internal static class DevelopmentSeedData
{
    public static DevelopmentSeedGraph Build(DateOnly today) => new Builder(today).Build();

    private readonly record struct LineSpec(
        AccountId Account,
        long Amount,
        ReconciliationStatus Status,
        LoanPartId? LoanPart = null
    );

    /// <summary>
    /// One merchant in the everyday card-spend stream: the days it appears on (a function of the
    /// date's day number), the Account its n-th payment goes to, the statement names it rotates
    /// through, and the range its amounts fall in (cents, minimum plus up to the spread).
    /// </summary>
    private sealed record EverydaySpend(
        Func<int, bool> OnDay,
        Func<int, Account> Contra,
        Counterparty Counterparty,
        string[] StatementNames,
        long MinimumAmount,
        long AmountSpread,
        string Description = "Card payment",
        string? CounterpartyAccountNumber = null
    );

    /// <summary>One counter-side leg of a seeded loan payment, attributed to its Loan Part.</summary>
    private readonly record struct LoanLineSpec(LoanPart Part, AccountId Account, long Amount);

    private sealed class Builder
    {
        private static readonly CurrencyCode Eur = new("EUR");

        private const long MonthlySalary = 520_000;

        private readonly DateOnly _today;
        private readonly DateTime _structuralCreatedAt;

        private readonly List<Account> _accounts = [];
        private readonly List<Counterparty> _counterparties = [];
        private readonly List<BankAccount> _bankAccounts = [];
        private readonly List<JournalEntry> _journalEntries = [];
        private readonly List<BankTransaction> _bankTransactions = [];
        private readonly List<Loan> _loans = [];
        private readonly List<LoanPart> _loanParts = [];
        private readonly List<LoanPartRatePeriod> _loanPartRatePeriods = [];
        private readonly List<JournalEntryTemplate> _journalEntryTemplates = [];

        // Disambiguates RawSource so the (BankAccountId, RowHash) unique index never collides,
        // even for two grocery runs of the same amount in the same month.
        private int _sequence;

        public Builder(DateOnly today)
        {
            _today = today;
            _structuralCreatedAt = Utc(FirstOfMonth(today).AddMonths(-12));
        }

        public DevelopmentSeedGraph Build()
        {
            // Chart of accounts: non-postable parents (ADR-0019) with postable leaves, all EUR.
            var checking = Leaf("1100", "Checking", AccountType.Asset);
            var savings = Leaf("1200", "Savings", AccountType.Asset, horizon: Horizon.MediumTerm);

            // Illiquid world: not day-to-day money, so excluded from liquid net worth — together
            // with the mortgage these keep the dev dashboard's two net-worth figures visibly apart.
            var investments = Leaf("1300", "Investments", AccountType.Asset, liquid: false);
            var home = Leaf("1400", "Home", AccountType.Asset, liquid: false);

            // Construction deposit (ADR-0037): undisbursed mortgage money earmarked for building, a
            // real (non-loan-managed) Illiquid savings Asset the lender pays interest into and then
            // settles against the loan payment.
            var constructionDeposit = Leaf(
                "1500",
                "Construction Deposit",
                AccountType.Asset,
                liquid: false
            );

            var creditCard = Leaf("2100", "Credit Card", AccountType.Liability);

            // The mortgage as a Loan subtree (ADR-0025): one non-postable parent, one postable
            // Illiquid leaf per part — an annuity part and an interest-only part with different
            // rates, a typical multi-part mortgage shape.
            var mortgage = AddAccount(
                "2200",
                "Mortgage",
                AccountType.Liability,
                postable: false,
                liquid: false,
                parent: null
            );
            var mortgagePart1 = Leaf(
                "2210",
                "Mortgage · Part 1",
                AccountType.Liability,
                mortgage,
                liquid: false
            );
            var mortgagePart2 = Leaf(
                "2220",
                "Mortgage · Part 2",
                AccountType.Liability,
                mortgage,
                liquid: false
            );

            // Counter-account for revaluations of the illiquid assets (the seeded Opening
            // Balances equity account stays reserved for onboarding entries).
            var unrealizedGains = Leaf("3800", "Unrealized Gains", AccountType.Equity);

            var salary = Leaf("4100", "Salary", AccountType.Income);
            var interest = Leaf("4200", "Interest Received", AccountType.Income);
            var depositInterest = Leaf("4250", "Construction Deposit Interest", AccountType.Income);
            var taxReturn = Leaf("4300", "Tax Return", AccountType.Income);

            var housing = Branch("5100", "Housing", AccountType.Expense);
            var taxes = Leaf("5110", "Taxes", AccountType.Expense, housing);
            var housingInsurance = Leaf("5120", "Insurance", AccountType.Expense, housing);
            var maintenance = Leaf("5130", "Maintenance", AccountType.Expense, housing);
            var mortgageInterest = Leaf("5140", "Mortgage Interest", AccountType.Expense, housing);

            var utilities = Branch("5200", "Utilities", AccountType.Expense);
            var energy = Leaf("5210", "Energy", AccountType.Expense, utilities);
            var water = Leaf("5220", "Water", AccountType.Expense, utilities);
            var internetAndPhone = Leaf("5230", "Internet & Phone", AccountType.Expense, utilities);

            var household = Branch("5300", "Household", AccountType.Expense);
            var groceries = Leaf("5310", "Groceries", AccountType.Expense, household);

            var transport = Leaf("5400", "Transport", AccountType.Expense);
            // Car is a non-postable branch that nests two extra levels deep
            // (Insurance → Liability/Comprehensive), so the chart of accounts
            // exercises a 4-level path for the nested-tree UI.
            var car = Branch("5410", "Car", AccountType.Expense, transport);
            var fuel = Leaf("5411", "Fuel", AccountType.Expense, car);
            var carInsurance = Branch("5412", "Insurance", AccountType.Expense, car);
            var carLiability = Leaf("5413", "Liability", AccountType.Expense, carInsurance);
            var carComprehensive = Leaf("5414", "Comprehensive", AccountType.Expense, carInsurance);
            var carMaintenance = Leaf("5415", "Maintenance", AccountType.Expense, car);
            var publicTransport = Leaf("5420", "Public Transport", AccountType.Expense, transport);
            var bike = Leaf("5430", "Bike", AccountType.Expense, transport);

            var health = Leaf("5500", "Health", AccountType.Expense);
            var healthInsurance = Leaf("5510", "Insurance", AccountType.Expense, health);
            var medical = Leaf("5520", "Medical Expenses", AccountType.Expense, health);
            var sports = Leaf("5530", "Sports", AccountType.Expense, health);

            var lifestyle = Leaf("5700", "Lifestyle", AccountType.Expense);
            var eatingInAndOut = Leaf("5710", "Eating In & Out", AccountType.Expense, lifestyle);
            var holidays = Leaf("5720", "Holidays", AccountType.Expense, health);
            var shopping = Leaf("5730", "Shopping", AccountType.Expense, health);
            var activities = Leaf("5740", "Activities", AccountType.Expense, health);
            var subscriptions = Leaf("5750", "Subscriptions", AccountType.Expense, health);

            var misc = Leaf("5800", "Miscellaneous", AccountType.Expense);
            var financial = Leaf("5810", "Financial", AccountType.Expense, misc);
            var education = Leaf("5820", "Education & Training", AccountType.Expense, misc);
            var gifts = Leaf("5830", "Gifts", AccountType.Expense, misc);

            // Counterparties.
            var employer = Counterparty("Acme Corp");
            var supermarket = Counterparty("Albert Heijn");
            var utilityCo = Counterparty("Vattenfall");
            var cafe = Counterparty("Café Central");
            var lender = Counterparty("Big Bank");
            var transitCo = Counterparty("NS");
            var telecom = Counterparty("KPN");
            var healthInsurer = Counterparty("Zilveren Kruis");
            var gym = Counterparty("Basic-Fit");
            var streaming = Counterparty("Netflix");
            var bank = Counterparty("ABN AMRO");
            var taxOffice = Counterparty("Belastingdienst");
            var housingInsurer = Counterparty("Centraal Beheer");
            var handyman = Counterparty("Klusbedrijf Jansen");
            var waterCo = Counterparty("Vitens");
            var garage = Counterparty("Garage Bosch");
            var fuelStation = Counterparty("Shell");
            var carInsurer = Counterparty("Allianz");
            var bikeShop = Counterparty("Swapfiets");
            var dentist = Counterparty("Tandartspraktijk");
            var travelCo = Counterparty("TUI");
            var clothingStore = Counterparty("Zalando");
            var ticketing = Counterparty("Ticketmaster");
            var school = Counterparty("Coursera");
            var onlineStore = Counterparty("Coolblue");
            var creditCardCo = Counterparty("ICS");
            var broker = Counterparty("DeGiro");
            var secondSupermarket = Counterparty("Jumbo");
            var coffeeShop = Counterparty("Starbucks");
            var lunchPlace = Counterparty("Bagels & Beans");
            var drugstore = Counterparty("Etos");
            var marketplace = Counterparty("Bol.com");
            var foodDelivery = Counterparty("Thuisbezorgd");
            var contractor = Counterparty("Bouwbedrijf Van Dijk");

            // Bank accounts (your side) linked to the postable asset leaves.
            var checkingBank = BankAccount(checking, BankAccountType.Current, "NL01BALA0000000001");
            var savingsBank = BankAccount(savings, BankAccountType.Savings, "NL01BALA0000000002");

            // The construction deposit's own statement (ADR-0037), keyed by the loan number rather
            // than an IBAN.
            var depositBank = DepositBankAccount(constructionDeposit, "1234567890", lender.Name);

            // The lender's account: monthly debits reference this IBAN as their counterparty
            // account number, which is what resolves the Inbox's loan-payment hint (ADR-0025).
            const string lenderIban = "NL45BIGB0001234567";
            CounterpartyBankAccount(lender, lenderIban);

            // A payment processor's IBAN (Adyen-style) that routes several merchants. It was linked
            // to Thuisbezorgd when that merchant was first categorized, so Zalando rows paid through
            // the same IBAN resolve to the wrong Counterparty by IBAN alone, which the learned
            // Suggestion (ADR-0043) corrects from the statement text.
            const string processorIban = "NL35ADYB0000000001";
            CounterpartyBankAccount(foodDelivery, processorIban);

            // The Loan over the mortgage subtree: an annuity part (€240k at 3.6%, fixed 10y)
            // and an interest-only part (€60k at 2.9%, fixed 5y), both running 28 more years.
            var openingDateForLoan = FirstOfMonth(_today).AddMonths(-12);
            var loan = Loan("Home mortgage", lender, mortgageInterest, mortgage);
            var part1 = LoanPart(
                loan,
                "Part 1 · Annuity",
                LoanRepaymentType.Annuity,
                openingDateForLoan,
                openingDateForLoan.AddYears(28),
                mortgagePart1
            );
            RatePeriod(part1, openingDateForLoan, 3.6m, openingDateForLoan.AddYears(10));
            var part2 = LoanPart(
                loan,
                "Part 2 · Interest-only",
                LoanRepaymentType.InterestOnly,
                openingDateForLoan,
                openingDateForLoan.AddYears(28),
                mortgagePart2
            );
            RatePeriod(part2, openingDateForLoan, 2.9m, openingDateForLoan.AddYears(5));

            // A Construction deposit on the loan (ADR-0037): during the build the lender credits
            // interest into the deposit each month and settles it against that month's payment.
            loan.ConstructionDepositAccountId = constructionDeposit.Id;
            loan.ConstructionDepositInterestIncomeAccountId = depositInterest.Id;
            loan.ConstructionDepositAnnualRatePercent = 3.6m;

            // Opening balances against the seeded Opening Balances equity account (AccountSeed), dated
            // a year back so every running balance starts from a realistic position. Entered by hand,
            // so both legs are Reconciled and there is no bank import.
            var openingDate = FirstOfMonth(_today).AddMonths(-12);
            // Checking is kept deliberately lean — the buffer lives in Savings, which funds the
            // occasional big outflow (the summer holiday, a planned purchase) via a top-up transfer.
            Opening(checking, 200_000, openingDate); // €2,000.00
            Opening(savings, 3_300_000, openingDate); // €33,000.00
            Opening(investments, 1_500_000, openingDate); // €15,000.00
            Opening(home, 38_000_000, openingDate); // €380,000.00
            Opening(mortgagePart1, -24_000_000, openingDate); // €240,000.00 outstanding
            Opening(mortgagePart2, -6_000_000, openingDate); // €60,000.00 outstanding
            Opening(constructionDeposit, 4_000_000, openingDate); // €40,000.00 still in the deposit

            // Recurring monthly spend on the checking account — one row per category so the whole
            // chart of accounts carries a year of activity. (day, contra account, counterparty, cents).
            (
                int Day,
                Account Contra,
                Counterparty Counterparty,
                long Amount,
                string Description
            )[] monthly =
            [
                (3, internetAndPhone, telecom, -4_500, "Internet & phone"),
                (4, energy, utilityCo, -8_000, "Energy"),
                (5, healthInsurance, healthInsurer, -13_500, "Health insurance"),
                (6, groceries, supermarket, -5_200, "Groceries"),
                (8, sports, gym, -2_500, "Gym membership"),
                (10, eatingInAndOut, cafe, -2_750, "Dinner"),
                (13, subscriptions, streaming, -2_580, "Subscriptions"),
                (14, groceries, supermarket, -4_810, "Groceries"),
                (18, financial, bank, -350, "Account fee"),
                (15, fuel, fuelStation, -6_000, "Fuel"),
                (22, groceries, supermarket, -6_390, "Groceries"),
                (26, investments, broker, -25_000, "Investment contribution"),
            ];

            // Periodic spend (annual / quarterly / occasional), keyed off the calendar month so the
            // year shows seasonality. The tax refund is the lone inflow. (when, day, contra, cp, cents).
            (
                Func<int, bool> When,
                int Day,
                Account Contra,
                Counterparty Counterparty,
                long Amount,
                string Description
            )[] periodic =
            [
                (month => month == 3, 9, taxes, taxOffice, -45_000, "Municipal taxes"),
                (
                    month => month == 1,
                    15,
                    housingInsurance,
                    housingInsurer,
                    -28_000,
                    "Home insurance"
                ),
                (month => month is 6 or 11, 12, maintenance, handyman, -15_000, "Home maintenance"),
                (month => month % 3 == 1, 20, water, waterCo, -3_000, "Water"),
                (month => month % 3 == 2, 16, carMaintenance, garage, -9_000, "Car service"),
                (month => month == 2, 14, carLiability, carInsurer, -42_000, "Car liability cover"),
                (
                    month => month == 8,
                    14,
                    carComprehensive,
                    carInsurer,
                    -31_000,
                    "Car comprehensive cover"
                ),
                (month => month == 4, 11, bike, bikeShop, -3_500, "Bike repair"),
                (month => month is 2 or 9, 19, medical, dentist, -4_500, "Dentist"),
                (month => month == 7, 5, holidays, travelCo, -180_000, "Summer holiday"),
                (month => month is 4 or 11, 24, shopping, clothingStore, -12_000, "Clothing"),
                (month => month is 5 or 10, 21, activities, ticketing, -6_000, "Concert tickets"),
                (month => month == 9, 7, education, school, -25_000, "Online course"),
                (month => month == 5, 13, taxReturn, taxOffice, 60_000, "Tax refund"),
            ];

            // The fixed shape of the seeded monthly mortgage payment (a simplification — a real
            // annuity shifts principal and interest over time). Gross total is what the bank would
            // collect with no deposit.
            const long part1Principal = 42_000;
            const long part1Interest = 71_500;
            const long part2Interest = 14_500;
            const long grossTotal = part1Principal + part1Interest + part2Interest;

            // The Construction deposit balance, tracked alongside the ledger so each month's
            // deposit-interest credit reflects the balance at that month's start (ADR-0037). It opens
            // at €40,000 and tapers as draws fund the build, so the credit visibly shrinks over the year.
            var depositBalance = 4_000_000L;
            const decimal depositRate = 3.6m;

            // Trailing 12 months of recurring activity. The current month (m == 0) is naturally
            // truncated to <= today by OnDay, so month-to-date views are always partially filled.
            for (var m = 11; m >= 0; m--)
            {
                var monthStart = FirstOfMonth(_today).AddMonths(-m);
                var reconciled = m >= 10; // oldest months demonstrate the frozen Reconciled state.

                // The Deposit-interest credit for this month, off the balance at month start
                // (the draw below lands later in the month, so it only affects later months). The
                // same month's payment settles exactly this amount, so the balance nets back.
                var depositCredit = DepositInterestCredit(depositBalance, depositRate);

                // The monthly loan payment in its loan-aware shape (ADR-0025): bank line
                // Cleared, principal on the annuity part, one interest line per part, each
                // counter-line attributed to its Loan Part, plus the Deposit settlement leg
                // (ADR-0037) funding part of it, so the bank debit is the gross minus the
                // settlement. The Rentevergoeding and Verrekening rows come from the deposit
                // statement. Last month's Verrekening waits in the Inbox with its settlement leg
                // Uncleared, so it is an Attach match. The current month's debit and credit stay
                // in the Inbox too, so the loan-payment hint has something to point at.
                if (m > 0)
                {
                    OnDay(monthStart, 1, d =>
                    {
                        Categorized(
                            depositBank,
                            constructionDeposit,
                            depositInterest,
                            lender,
                            depositCredit,
                            "Rentevergoeding",
                            d
                        );
                        LoanPayment(
                            checkingBank,
                            checking,
                            lender,
                            lenderIban,
                            d,
                            depositBank,
                            constructionDeposit,
                            depositCredit,
                            settlementAttached: m > 1,
                            new LoanLineSpec(part1, mortgagePart1.Id, part1Principal),
                            new LoanLineSpec(part1, mortgageInterest.Id, part1Interest),
                            new LoanLineSpec(part2, mortgageInterest.Id, part2Interest)
                        );
                    });
                }
                else
                {
                    OnDay(monthStart, 1, d =>
                    {
                        Inbox(depositBank, d, depositCredit, "Rentevergoeding", lender.Name);
                        Inbox(
                            checkingBank,
                            d,
                            -(grossTotal - depositCredit),
                            "Mortgage payment",
                            lender.Name,
                            lenderIban
                        );
                    });
                }

                foreach (var s in monthly)
                    OnDay(monthStart, s.Day, d =>
                        Categorized(
                            checkingBank,
                            checking,
                            s.Contra,
                            s.Counterparty,
                            s.Amount,
                            s.Description,
                            d
                        )
                    );

                foreach (var p in periodic)
                    if (p.When(monthStart.Month))
                        OnDay(monthStart, p.Day, d =>
                            Categorized(
                                checkingBank,
                                checking,
                                p.Contra,
                                p.Counterparty,
                                p.Amount,
                                p.Description,
                                d
                            )
                        );

                // Revolving credit card: a purchase on the card (no bank import) and its repayment
                // from checking, so the card balance oscillates around zero across the month.
                OnDay(monthStart, 15, d =>
                    Cash(shopping, creditCard, onlineStore, 3_900, "Card purchase", d)
                );
                OnDay(monthStart, 27, d =>
                    Categorized(
                        checkingBank,
                        checking,
                        creditCard,
                        creditCardCo,
                        -3_900,
                        "Credit card payment",
                        d
                    )
                );

                // Cash entry: a real posting with no imported BankTransaction — stays Uncleared.
                OnDay(monthStart, 17, d =>
                    Cash(checking, publicTransport, transitCo, -1_990, "Train ticket", d)
                );

                // Income, attached on import (debit-positive on the asset side). Sized to roughly
                // cover checking's committed monthly outflows — mortgage, the savings sweep,
                // investing, the recurring bills and the everyday card spend — so the lean checking
                // balance holds steady month to month; the lumpy annual costs are funded from
                // Savings instead.
                OnDay(monthStart, 25, d =>
                    Categorized(
                        checkingBank,
                        checking,
                        salary,
                        employer,
                        MonthlySalary,
                        "Monthly salary",
                        d,
                        reconciled
                    )
                );

                // Self-transfer: both sibling bank rows present, both legs Cleared.
                OnDay(monthStart, 28, d =>
                    SelfTransfer(checkingBank, checking, savingsBank, savings, 100_000, d)
                );

                // Each July a top-up the other way — Savings → Checking — funds the summer holiday,
                // so the lean checking balance does not crater the month the holiday lands.
                if (monthStart.Month == 7)
                    OnDay(monthStart, 1, d =>
                        SelfTransfer(
                            savingsBank,
                            savings,
                            checkingBank,
                            checking,
                            180_000,
                            d,
                            "Transfer to checking",
                            "Holiday fund"
                        )
                    );

                // Quarterly savings interest — a cash posting on the savings side.
                if (monthStart.Month % 3 == 0)
                    OnDay(monthStart, 2, d =>
                        Cash(savings, interest, null, 250, "Savings interest", d)
                    );

                // Quarterly portfolio revaluation against Unrealized Gains — mostly growth with
                // one losing quarter so both directions appear. Hand entries, no bank import.
                if (monthStart.Month % 3 == 0)
                    OnDay(monthStart, 30, d =>
                        Cash(
                            investments,
                            unrealizedGains,
                            null,
                            PortfolioRevaluation(monthStart.Month),
                            "Portfolio revaluation",
                            d
                        )
                    );

                // Annual WOZ-style home revaluation — once a year, like the municipal assessment.
                if (monthStart.Month == 2)
                    OnDay(monthStart, 20, d =>
                        Cash(home, unrealizedGains, null, 1_200_000, "WOZ revaluation", d)
                    );

                // Construction deposit draws (Uitbetaling, ADR-0037): the lender pays the contractor
                // straight from the deposit as the build progresses, so the deposit (an Illiquid
                // Asset) shrinks and the Home value rises. Three €9,000 draws taper the deposit
                // from €40,000 to €13,000, so the monthly interest credit shrinks with it.
                if (m is 9 or 6 or 3)
                {
                    OnDay(monthStart, 9, d =>
                        Categorized(
                            depositBank,
                            constructionDeposit,
                            home,
                            contractor,
                            -900_000,
                            "Uitbetaling bouwdepot",
                            d
                        )
                    );
                    depositBalance -= 900_000;
                }
            }

            // Everyday card spend: a few small debit-card payments most days, so the ledger holds
            // enough confirmed rows for Suggestions to calibrate (ADR-0043) and carries the noise
            // that makes them interesting: several spellings of one merchant, a merchant split
            // across several Accounts, and merchants sharing one processor IBAN. Which merchants
            // appear on a day is a fixed function of the date, so every rebuild is identical.
            EverydaySpend[] everyday =
            [
                new(
                    n => n % 7 is not (3 or 6),
                    _ => groceries,
                    supermarket,
                    [
                        "ALBERT HEIJN 1021 AMSTERDAM",
                        "AH to go 5534 UTRECHT",
                        "Albert Heijn 1478",
                        "AH ZWOLLE STATION",
                    ],
                    800,
                    5_000
                ),
                new(
                    n => n % 7 == 6,
                    _ => groceries,
                    secondSupermarket,
                    ["JUMBO ZWOLLE 4411", "Jumbo Amsterdam Noord"],
                    1_500,
                    5_000
                ),
                new(
                    n => n % 7 is 1 or 3 or 5,
                    _ => eatingInAndOut,
                    coffeeShop,
                    ["STARBUCKS AMS CS", "Starbucks Utrecht"],
                    350,
                    300
                ),
                new(
                    n => n % 4 == 0,
                    _ => eatingInAndOut,
                    lunchPlace,
                    ["BAGELS & BEANS 012", "Bagels&Beans Zwolle"],
                    900,
                    700
                ),
                new(
                    n => n % 4 == 1,
                    _ => publicTransport,
                    transitCo,
                    ["NS GROEP IZ NS REIZIGERS", "NS Reizigers"],
                    450,
                    2_000
                ),
                new(
                    n => n % 14 == 3,
                    _ => fuel,
                    fuelStation,
                    ["SHELL 0345 ZWOLLE", "Shell Express 221"],
                    5_000,
                    2_500
                ),
                new(n => n % 30 == 7, _ => medical, drugstore, ["ETOS 7781 ZWOLLE"], 600, 1_900),
                // Bol.com sells everything, so its orders land on Shopping, Gifts or Education (books)
                // with no way to tell them apart by text: these rows stay below the pre-fill cutoff.
                new(
                    n => n % 5 == 4,
                    i =>
                        (i % 3) switch
                        {
                            0 => shopping,
                            1 => gifts,
                            _ => education,
                        },
                    marketplace,
                    ["Bol.com"],
                    1_500,
                    5_000,
                    "Bol.com order"
                ),
                new(
                    n => n % 9 == 2,
                    _ => eatingInAndOut,
                    foodDelivery,
                    ["Thuisbezorgd.nl"],
                    1_800,
                    1_700,
                    "Thuisbezorgd order",
                    processorIban
                ),
                new(
                    n => n % 30 == 18,
                    _ => shopping,
                    clothingStore,
                    ["Zalando SE"],
                    3_000,
                    6_000,
                    "Zalando order",
                    processorIban
                ),
            ];
            // The long tail: merchants paid exactly once, as every real ledger has. They are what
            // a first-time merchant looks like to the engine, so calibration learns not to trust
            // a weak match (a shared city name, say) enough to pre-fill it.
            (string StatementName, string Name, Account Contra)[] oneOffs =
            [
                ("HEMA AMSTERDAM 0212", "HEMA", shopping),
                ("Action Zwolle 1187", "Action", shopping),
                ("MEDIAMARKT UTRECHT", "MediaMarkt", shopping),
                ("IKEA Amsterdam", "IKEA", shopping),
                ("Blokker Zwolle", "Blokker", shopping),
                ("Pathe Tuschinski", "Pathé", activities),
                ("RIJKSMUSEUM AMSTERDAM", "Rijksmuseum", activities),
                ("Efteling", "Efteling", activities),
                ("Kinepolis Utrecht", "Kinepolis", activities),
                ("ESCAPE ROOM ZWOLLE", "Escape Room Zwolle", activities),
                ("Boekhandel Waanders ZWOLLE", "Waanders", education),
                ("Readshop Utrecht CS", "The Read Shop", education),
                ("Udemy", "Udemy", education),
                ("Intertoys Amersfoort", "Intertoys", gifts),
                ("BLOEMENKIOSK UTRECHT CS", "Bloemenkiosk", gifts),
                ("Douglas Amsterdam", "Douglas", gifts),
                ("Rituals Utrecht", "Rituals", gifts),
                ("Xenos Amsterdam", "Xenos", gifts),
                ("APOTHEEK ZWOLLE ZUID", "Apotheek Zwolle Zuid", medical),
                ("Fysio Centrum Utrecht", "Fysio Centrum", medical),
                ("Pearle Opticiens ZWOLLE", "Pearle", medical),
                ("TANKSTATION DE VAART", "Tankstation De Vaart", fuel),
                ("Fietsenmaker de Spaak", "De Spaak", bike),
                ("Restaurant De Librije ZWOLLE", "De Librije", eatingInAndOut),
                ("PIZZERIA DA MARIO", "Da Mario", eatingInAndOut),
                ("Wagamama Amsterdam", "Wagamama", eatingInAndOut),
                ("Cafe de Zwart", "Café de Zwart", eatingInAndOut),
                ("Coffeecompany Amsterdam", "Coffeecompany", eatingInAndOut),
                ("GAMMA ZWOLLE", "Gamma", maintenance),
                ("Praxis Utrecht", "Praxis", maintenance),
                ("Karwei Amsterdam", "Karwei", maintenance),
                ("DECATHLON AMSTERDAM", "Decathlon", sports),
                ("Bever Utrecht", "Bever", sports),
                ("Tennisclub Zwolle", "Tennisclub Zwolle", sports),
                ("Booking.com", "Booking.com", holidays),
                ("KLM 0742", "KLM", holidays),
                ("Transavia", "Transavia", holidays),
                ("CAMPING DE KUILEN", "Camping De Kuilen", holidays),
                ("Hotel Mercure Utrecht", "Mercure", holidays),
                ("Lidl Amersfoort", "Lidl", groceries),
                ("DIRK VD BROEK AMSTERDAM", "Dirk", groceries),
                ("Ekoplaza Utrecht", "Ekoplaza", groceries),
                ("Marqt Amsterdam", "Marqt", groceries),
                ("SLAGERIJ DE BOER ZWOLLE", "Slagerij De Boer", groceries),
                ("Bakkerij Bart Utrecht", "Bakker Bart", eatingInAndOut),
                ("FEBO AMSTERDAM", "FEBO", eatingInAndOut),
                ("Vapiano Utrecht", "Vapiano", eatingInAndOut),
                ("New York Pizza ZWOLLE", "New York Pizza", eatingInAndOut),
                ("Sushi Time Amersfoort", "Sushi Time", eatingInAndOut),
                ("COOLCAT UTRECHT", "CoolCat", shopping),
                ("Primark Amsterdam", "Primark", shopping),
                ("Only Zwolle", "Only", shopping),
                ("Leen Bakker Utrecht", "Leen Bakker", maintenance),
                ("Hornbach Amsterdam", "Hornbach", maintenance),
                ("ANWB Winkel Utrecht", "ANWB", carMaintenance),
                ("Artis Amsterdam", "Artis", activities),
                ("Bowling Zwolle", "Bowling Zwolle", activities),
                ("Sportschool Fit Utrecht", "Fit Utrecht", sports),
                ("Tandarts Zwolle Centrum", "Tandarts Zwolle", medical),
                ("Bruna Amersfoort", "Bruna", education),
            ];
            var oneOffIndex = 0;
            var occurrences = new int[everyday.Length];
            for (var day = FirstOfMonth(_today).AddMonths(-11); day <= _today; day = day.AddDays(1))
            {
                var n = day.DayNumber;
                for (var s = 0; s < everyday.Length; s++)
                {
                    var spend = everyday[s];
                    if (!spend.OnDay(n))
                        continue;

                    var i = occurrences[s]++;
                    CardPayment(
                        checkingBank,
                        checking,
                        spend.Contra(i),
                        spend.Counterparty,
                        -(spend.MinimumAmount + n * 7_919L % spend.AmountSpread),
                        spend.Description,
                        spend.StatementNames[i % spend.StatementNames.Length],
                        day,
                        spend.CounterpartyAccountNumber
                    );
                }

                if (n % 6 == 5 && oneOffIndex < oneOffs.Length)
                {
                    var oneOff = oneOffs[oneOffIndex++];
                    CardPayment(
                        checkingBank,
                        checking,
                        oneOff.Contra,
                        Counterparty(oneOff.Name),
                        -(500 + n * 7_919L % 7_500),
                        "Card payment",
                        oneOff.StatementName,
                        day,
                        counterpartyAccountNumber: null
                    );
                }
            }

            // Current-month Inbox: un-actioned bank rows (no JournalEntry) plus one Dismissed row.
            // Together they show every proposed exit (ADR-0044) and every Suggestion state
            // (ADR-0043): merchants with plenty of history arrive pre-filled, Bol.com only offers
            // its candidate Accounts, a Zalando payment through the processor IBAN is still
            // recognized as Zalando, first-time merchants get a new-Counterparty name, and both
            // legs of a transfer to savings arrive together, so one attaches to the entry the
            // other creates. The mortgage debit above carries the loan-payment hint, and last
            // month's Verrekening is an Attach match on its loan payment.
            Inbox(checkingBank, _today, -2_345, "Card payment", "ALBERT HEIJN 1021 AMSTERDAM");
            Inbox(checkingBank, _today.AddDays(-1), -6_420, "Card payment", "SHELL 0345 ZWOLLE");
            Inbox(checkingBank, _today.AddDays(-1), -495, "Card payment", "STARBUCKS AMS CS");
            Inbox(checkingBank, _today, -3_450, "Bol.com order", "Bol.com");
            Inbox(
                checkingBank,
                _today.AddDays(-2),
                -5_995,
                "Zalando order",
                "Zalando SE",
                processorIban
            );
            Inbox(checkingBank, _today.AddDays(-3), -1_289, "Card payment", "KRUIDVAT 4411");
            Inbox(checkingBank, _today.AddDays(-2), -1_280, "Spotify", "Spotify AB");
            Inbox(
                checkingBank,
                _today.AddDays(-1),
                -50_000,
                "Naar spaarrekening",
                "Developer",
                savingsBank.Iban
            );
            Inbox(
                savingsBank,
                _today.AddDays(-1),
                50_000,
                "Van betaalrekening",
                "Developer",
                checkingBank.Iban
            );
            // A lone transfer to savings whose other leg is not imported yet: a self-transfer
            // Suggestion, always pre-filled.
            Inbox(
                checkingBank,
                _today,
                -25_000,
                "Naar spaarrekening",
                "Developer",
                savingsBank.Iban
            );

            // The savings leg of a transfer already categorized from checking: its entry is the
            // row's only Attach match, so it arrives pre-selected (the Attach hint).
            PendingSelfTransfer(
                checkingBank,
                checking,
                savingsBank,
                savings,
                30_000,
                _today.AddDays(-3)
            );
            Inbox(
                savingsBank,
                _today.AddDays(-2),
                30_000,
                "Van betaalrekening",
                "Developer",
                checkingBank.Iban
            );

            // Two equal transfers to savings a couple of days apart, with one savings row between
            // them: both entries are Attach matches, so the user picks one.
            PendingSelfTransfer(
                checkingBank,
                checking,
                savingsBank,
                savings,
                7_500,
                _today.AddDays(-5)
            );
            PendingSelfTransfer(
                checkingBank,
                checking,
                savingsBank,
                savings,
                7_500,
                _today.AddDays(-3)
            );
            Inbox(
                savingsBank,
                _today.AddDays(-4),
                7_500,
                "Van betaalrekening",
                "Developer",
                checkingBank.Iban
            );

            // A savings row with no counter-account number whose transfer entry lies outside the
            // Attach window: no Attach match, but Find another entry (the wide picker) shows it.
            PendingSelfTransfer(
                checkingBank,
                checking,
                savingsBank,
                savings,
                12_000,
                _today.AddDays(-12)
            );
            Inbox(savingsBank, _today.AddDays(-1), 12_000, "Overboeking", counterpartyName: null);

            Dismissed(
                checkingBank,
                _today.AddDays(-1),
                -100,
                "Bank verification micro-charge",
                "Test transaction"
            );

            // Outlook templates (ADR-0027): user-confirmed recurring patterns the forward-looking
            // Projection runs on. Pinned to the Liquid checking/savings accounts and keyed on the
            // same counterparty / counter-account as the postings above, so Occurrence matching
            // recognizes the seeded actuals and excludes them from the Typical-spend band (rather
            // than double-counting). ExpectedAmount is raw ledger-signed on the pinned leg: outflow
            // negative, inflow positive. Anchors sit on a real past occurrence so cadence stepping
            // lines up with the ledger. Groceries, dining and ad-hoc spend stay untemplated — they
            // are exactly the everyday residual the Typical-spend band is meant to capture.
            Template("Salary", checking, salary, employer, Cadence.Monthly, 25, MonthlySalary);

            // The mortgage payment is the single biggest recurring outflow — keyed on the lender
            // counterparty so it matches the loan-aware payments above (whose net drifts with the
            // deposit offset, comfortably inside the amount band) and lands in the expected
            // recurring line instead of polluting the everyday Typical-spend band.
            Template(
                "Mortgage payment",
                checking,
                mortgageInterest,
                lender,
                Cadence.Monthly,
                1,
                -124_000
            );
            Template(
                "Internet & phone",
                checking,
                internetAndPhone,
                telecom,
                Cadence.Monthly,
                3,
                -4_500
            );
            Template("Energy", checking, energy, utilityCo, Cadence.Monthly, 4, -8_000);
            Template(
                "Health insurance",
                checking,
                healthInsurance,
                healthInsurer,
                Cadence.Monthly,
                5,
                -13_500
            );
            Template("Gym membership", checking, sports, gym, Cadence.Monthly, 8, -2_500);
            Template(
                "Subscriptions",
                checking,
                subscriptions,
                streaming,
                Cadence.Monthly,
                13,
                -2_580
            );
            Template(
                "Investment contribution",
                checking,
                investments,
                broker,
                Cadence.Monthly,
                26,
                -25_000
            );

            // The standing checking → savings transfer: a recurring commitment with no P&L leg, so
            // it is keyed on its counter liquid account. Mirrored on each side of the move.
            Template("Transfer to savings", checking, savings, null, Cadence.Monthly, 28, -100_000);
            Template(
                "Transfer from checking",
                savings,
                checking,
                null,
                Cadence.Monthly,
                28,
                100_000
            );

            // Quarterly and annual commitments — these shape the year-end figure (the big summer
            // holiday outflow, the spring tax refund inflow, the annual insurance and taxes).
            Template(
                "Water",
                checking,
                water,
                waterCo,
                Cadence.Quarterly,
                m => m % 3 == 1,
                20,
                -3_000
            );
            Template(
                "Car service",
                checking,
                carMaintenance,
                garage,
                Cadence.Quarterly,
                m => m % 3 == 2,
                16,
                -9_000
            );
            Template(
                "Municipal taxes",
                checking,
                taxes,
                taxOffice,
                Cadence.Yearly,
                m => m == 3,
                9,
                -45_000
            );
            Template(
                "Home insurance",
                checking,
                housingInsurance,
                housingInsurer,
                Cadence.Yearly,
                m => m == 1,
                15,
                -28_000
            );
            Template(
                "Summer holiday",
                checking,
                holidays,
                travelCo,
                Cadence.Yearly,
                m => m == 7,
                5,
                -180_000
            );

            // The Savings → Checking top-up that funds the holiday, mirrored on both accounts, so
            // the projection shows checking topped up (and savings drawn down) the month it lands —
            // not a lean checking account cratering every July.
            Template(
                "Holiday fund transfer",
                checking,
                savings,
                null,
                Cadence.Yearly,
                m => m == 7,
                1,
                180_000
            );
            Template(
                "Holiday fund transfer",
                savings,
                checking,
                null,
                Cadence.Yearly,
                m => m == 7,
                1,
                -180_000
            );
            Template(
                "Tax refund",
                checking,
                taxReturn,
                taxOffice,
                Cadence.Yearly,
                m => m == 5,
                13,
                60_000
            );

            // A planned one-off (Cadence.Once): a purchase scheduled for next month, with no
            // matching posting yet — it shows purely as an upcoming expected item in the Outlook.
            var laptopDate = FirstOfMonth(_today).AddMonths(1).AddDays(11);
            Template(
                "New laptop",
                checking,
                shopping,
                onlineStore,
                Cadence.Once,
                laptopDate,
                -150_000
            );

            // …funded by a one-off Savings → Checking top-up the same month, mirrored on both
            // accounts so neither side dips when the planned purchase lands.
            Template(
                "Laptop fund transfer",
                checking,
                savings,
                null,
                Cadence.Once,
                laptopDate,
                150_000
            );
            Template(
                "Laptop fund transfer",
                savings,
                checking,
                null,
                Cadence.Once,
                laptopDate,
                -150_000
            );

            return new DevelopmentSeedGraph
            {
                Accounts = _accounts,
                Counterparties = _counterparties,
                BankAccounts = _bankAccounts,
                JournalEntries = _journalEntries,
                BankTransactions = _bankTransactions,
                Loans = _loans,
                LoanParts = _loanParts,
                LoanPartRatePeriods = _loanPartRatePeriods,
                JournalEntryTemplates = _journalEntryTemplates,
            };
        }

        // A categorized bank row: a balanced entry whose bank-side line is Cleared (or Reconciled),
        // plus the imported BankTransaction attached to it. The bank-tx amount equals the bank-side
        // line amount under the deliberate raw-equality match (ADR-0012).
        private void Categorized(
            BankAccount bank,
            Account bankSide,
            Account contra,
            Counterparty counterparty,
            long bankSideAmount,
            string description,
            DateOnly date,
            bool reconciled = false
        )
        {
            var status = reconciled
                ? ReconciliationStatus.Reconciled
                : ReconciliationStatus.Cleared;
            var entry = AddEntry(
                date,
                description,
                counterparty.Id,
                new LineSpec(bankSide.Id, bankSideAmount, status),
                new LineSpec(contra.Id, -bankSideAmount, ReconciliationStatus.Uncleared)
            );
            AddBankTransaction(
                bank.Id,
                date,
                bankSideAmount,
                description,
                counterparty.Name,
                entry.Id
            );
        }

        // A categorized debit-card payment whose statement names the merchant terminal rather than
        // the Counterparty, as card rows do.
        private void CardPayment(
            BankAccount bank,
            Account bankSide,
            Account contra,
            Counterparty counterparty,
            long bankSideAmount,
            string description,
            string statementName,
            DateOnly date,
            string? counterpartyAccountNumber
        )
        {
            var entry = AddEntry(
                date,
                description,
                counterparty.Id,
                new LineSpec(bankSide.Id, bankSideAmount, ReconciliationStatus.Cleared),
                new LineSpec(contra.Id, -bankSideAmount, ReconciliationStatus.Uncleared)
            );
            AddBankTransaction(
                bank.Id,
                date,
                bankSideAmount,
                description,
                statementName,
                entry.Id,
                counterpartyAccountNumber: counterpartyAccountNumber
            );
        }

        // A cash entry: no imported BankTransaction, so both lines stay Uncleared.
        private void Cash(
            Account assetSide,
            Account contra,
            Counterparty? counterparty,
            long assetSideAmount,
            string description,
            DateOnly date
        ) =>
            AddEntry(
                date,
                description,
                counterparty?.Id,
                new LineSpec(assetSide.Id, assetSideAmount, ReconciliationStatus.Uncleared),
                new LineSpec(contra.Id, -assetSideAmount, ReconciliationStatus.Uncleared)
            );

        // An opening balance: a single hand-entered entry pairing the account against the seeded
        // Opening Balances equity account (AccountSeed). Both legs Reconciled; no bank import.
        private void Opening(Account account, long amount, DateOnly date) =>
            AddEntry(
                date,
                "Opening balance",
                counterpartyId: null,
                new LineSpec(account.Id, amount, ReconciliationStatus.Reconciled),
                new LineSpec(
                    AccountSeed.OpeningBalancesId,
                    -amount,
                    ReconciliationStatus.Reconciled
                )
            );

        // A self-transfer between two own accounts, with both statement rows imported and attached.
        // Descriptions default to the monthly savings sweep; a top-up the other way (Savings →
        // Checking, to fund a big outflow) passes its own labels.
        private void SelfTransfer(
            BankAccount fromBank,
            Account from,
            BankAccount toBank,
            Account to,
            long amount,
            DateOnly date,
            string fromDescription = "Transfer to savings",
            string toDescription = "Transfer from checking"
        )
        {
            var entry = AddEntry(
                date,
                fromDescription,
                counterpartyId: null,
                new LineSpec(from.Id, -amount, ReconciliationStatus.Cleared),
                new LineSpec(to.Id, amount, ReconciliationStatus.Cleared)
            );
            AddBankTransaction(
                fromBank.Id,
                date,
                -amount,
                fromDescription,
                counterpartyName: null,
                entry.Id
            );
            AddBankTransaction(
                toBank.Id,
                date,
                amount,
                toDescription,
                counterpartyName: null,
                entry.Id
            );
        }

        // A transfer to another own account categorized from the sending side only: the sending
        // row is attached and its line Cleared, while the receiving line stays Uncleared for the
        // other statement's row to Attach (ADR-0012).
        private void PendingSelfTransfer(
            BankAccount fromBank,
            Account from,
            BankAccount toBank,
            Account to,
            long amount,
            DateOnly date
        )
        {
            if (date > _today)
                return;
            var entry = AddEntry(
                date,
                "Transfer to savings",
                counterpartyId: null,
                new LineSpec(from.Id, -amount, ReconciliationStatus.Cleared),
                new LineSpec(to.Id, amount, ReconciliationStatus.Uncleared)
            );
            AddBankTransaction(
                fromBank.Id,
                date,
                -amount,
                "Naar spaarrekening",
                "Developer",
                entry.Id,
                counterpartyAccountNumber: toBank.Iban
            );
        }

        // A loan payment in its loan-aware posted shape (ADR-0025): the single bank debit
        // covering every part, with each counter-line attributed to its Loan Part. During
        // construction a Deposit settlement leg (ADR-0037, a loan-level credit to the deposit
        // with no Loan Part) funds part of it, so the bank debit is the gross minus the
        // settlement. The deposit statement's Verrekening row attaches to that leg, or waits in
        // the Inbox with the leg Uncleared when `settlementAttached` is false. The bank-tx
        // carries the lender's IBAN so re-categorizing it later resolves the hint again.
        private void LoanPayment(
            BankAccount bank,
            Account bankSide,
            Counterparty lender,
            string lenderIban,
            DateOnly date,
            BankAccount depositBank,
            Account deposit,
            long settlement,
            bool settlementAttached,
            params LoanLineSpec[] parts
        )
        {
            var gross = parts.Sum(p => p.Amount);
            var net = gross - settlement;
            var specs = new List<LineSpec>(parts.Length + 2)
            {
                new(bankSide.Id, -net, ReconciliationStatus.Cleared),
            };
            foreach (var part in parts)
                specs.Add(
                    new LineSpec(
                        part.Account,
                        part.Amount,
                        ReconciliationStatus.Uncleared,
                        part.Part.Id
                    )
                );
            if (settlement > 0)
                specs.Add(
                    new LineSpec(
                        deposit.Id,
                        -settlement,
                        settlementAttached
                            ? ReconciliationStatus.Cleared
                            : ReconciliationStatus.Uncleared
                    )
                );

            var entry = AddEntry(date, "Mortgage payment", lender.Id, [.. specs]);
            AddBankTransaction(
                bank.Id,
                date,
                -net,
                "Mortgage payment",
                lender.Name,
                entry.Id,
                counterpartyAccountNumber: lenderIban
            );
            if (settlement > 0)
                AddBankTransaction(
                    depositBank.Id,
                    date,
                    -settlement,
                    "Verrekening i.v.m. maandbedrag",
                    lender.Name,
                    settlementAttached ? entry.Id : null
                );
        }

        // The Deposit-interest credit for a month (ADR-0037): the deposit balance at month start
        // times the monthly rate. Mirrors LoanProjectionService's fallback, so the seeded actuals
        // match the live proposal.
        private static long DepositInterestCredit(long depositBalance, decimal annualRatePercent)
        {
            if (depositBalance <= 0 || annualRatePercent <= 0m)
                return 0;
            return (long)
                Math.Round(
                    depositBalance * annualRatePercent / 100m / 12m,
                    0,
                    MidpointRounding.AwayFromZero
                );
        }

        // An Outlook recurring-item template (ADR-0027) pinned to a Liquid account, keyed on its
        // counter account and (when known) its counterparty. ExpectedAmount is raw ledger-signed on
        // the pinned leg. No SEPA ids are seeded, so matching falls to the counterparty / counter
        // account — exactly the signals the seeded postings carry.
        private JournalEntryTemplate Template(
            string name,
            Account account,
            Account counter,
            Counterparty? counterparty,
            Cadence cadence,
            DateOnly anchorDate,
            long expectedAmount
        )
        {
            var template = new JournalEntryTemplate
            {
                Id = new JournalEntryTemplateId(Guid.CreateVersion7()),
                Name = name,
                AccountId = account.Id,
                CounterAccountId = counter.Id,
                CounterpartyId = counterparty?.Id,
                Cadence = cadence,
                AnchorDate = anchorDate,
                ExpectedAmount = expectedAmount,
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _journalEntryTemplates.Add(template);
            return template;
        }

        // Monthly template anchored to the given day-of-month in the oldest seeded month, so the
        // anchor coincides with the first posted occurrence.
        private JournalEntryTemplate Template(
            string name,
            Account account,
            Account counter,
            Counterparty? counterparty,
            Cadence cadence,
            int day,
            long expectedAmount
        ) =>
            Template(
                name,
                account,
                counter,
                counterparty,
                cadence,
                FirstOfMonth(_today).AddMonths(-11).AddDays(day - 1),
                expectedAmount
            );

        // Quarterly / yearly template anchored to the first month in the trailing window whose
        // calendar month matches the predicate, so cadence stepping lands on the same months as the
        // seeded periodic postings (and matches them for Typical-spend exclusion).
        private JournalEntryTemplate Template(
            string name,
            Account account,
            Account counter,
            Counterparty? counterparty,
            Cadence cadence,
            Func<int, bool> when,
            int day,
            long expectedAmount
        ) =>
            Template(
                name,
                account,
                counter,
                counterparty,
                cadence,
                FirstMatchingMonth(when, day),
                expectedAmount
            );

        private DateOnly FirstMatchingMonth(Func<int, bool> when, int day)
        {
            for (var m = 11; m >= 0; m--)
            {
                var monthStart = FirstOfMonth(_today).AddMonths(-m);
                if (when(monthStart.Month))
                    return monthStart.AddDays(day - 1);
            }

            return FirstOfMonth(_today).AddMonths(-11).AddDays(day - 1);
        }

        private void Inbox(
            BankAccount bank,
            DateOnly date,
            long amount,
            string description,
            string? counterpartyName,
            string? counterpartyAccountNumber = null
        )
        {
            if (date <= _today)
                AddBankTransaction(
                    bank.Id,
                    date,
                    amount,
                    description,
                    counterpartyName,
                    journalEntryId: null,
                    counterpartyAccountNumber: counterpartyAccountNumber
                );
        }

        private void Dismissed(
            BankAccount bank,
            DateOnly date,
            long amount,
            string description,
            string reason
        )
        {
            if (date <= _today)
                AddBankTransaction(
                    bank.Id,
                    date,
                    amount,
                    description,
                    counterpartyName: null,
                    journalEntryId: null,
                    dismissed: (Utc(date), reason)
                );
        }

        private JournalEntry AddEntry(
            DateOnly date,
            string description,
            CounterpartyId? counterpartyId,
            params LineSpec[] lines
        )
        {
            var id = new JournalEntryId(Guid.CreateVersion7());
            var at = Utc(date);
            var entry = new JournalEntry
            {
                Id = id,
                Date = date,
                Description = description,
                CounterpartyId = counterpartyId,
                CreatedAt = at,
                UpdatedAt = at,
            };
            foreach (var spec in lines)
                entry.Lines.Add(AddLine(id, spec, at));
            _journalEntries.Add(entry);
            return entry;
        }

        private static JournalLine AddLine(JournalEntryId entryId, LineSpec spec, DateTime at) =>
            new()
            {
                Id = new JournalLineId(Guid.CreateVersion7()),
                JournalEntryId = entryId,
                AccountId = spec.Account,
                Amount = spec.Amount,
                ReconciliationStatus = spec.Status,
                LoanPartId = spec.LoanPart,
                CreatedAt = at,
                UpdatedAt = at,
            };

        private void AddBankTransaction(
            BankAccountId bankAccountId,
            DateOnly date,
            long amount,
            string description,
            string? counterpartyName,
            JournalEntryId? journalEntryId,
            (DateTime At, string Reason)? dismissed = null,
            string? counterpartyAccountNumber = null
        )
        {
            var raw = $"SEED;{date:yyyy-MM-dd};{amount};{description};{_sequence++}";
            var at = Utc(date);
            _bankTransactions.Add(
                new BankTransaction
                {
                    Id = new BankTransactionId(Guid.CreateVersion7()),
                    BankAccountId = bankAccountId,
                    BookingDate = date,
                    Money = new Money(amount, Eur),
                    Description = description,
                    CounterpartyName = counterpartyName,
                    CounterpartyAccountNumber = counterpartyAccountNumber,
                    RawSource = raw,
                    RowHash = Hash(raw),
                    JournalEntryId = journalEntryId,
                    DismissedAt = dismissed?.At,
                    DismissedReason = dismissed?.Reason,
                    CreatedAt = at,
                    UpdatedAt = at,
                }
            );
        }

        // Quarterly mark-to-market deltas for the Investments account, keyed off the calendar
        // month: growth in three quarters, one losing quarter (June), so reports show both signs.
        private static long PortfolioRevaluation(int month) =>
            month switch
            {
                3 => 40_000,
                6 => -25_000,
                9 => 55_000,
                12 => 35_000,
                _ => 0,
            };

        private Account Branch(
            string code,
            string name,
            AccountType type,
            Account? parent = null
        ) => AddAccount(code, name, type, postable: false, liquid: true, parent: parent?.Id);

        private Account Leaf(
            string code,
            string name,
            AccountType type,
            Account? parent = null,
            bool liquid = true,
            Horizon? horizon = null
        ) => AddAccount(code, name, type, postable: true, liquid, parent?.Id, horizon);

        private Account AddAccount(
            string code,
            string name,
            AccountType type,
            bool postable,
            bool liquid,
            AccountId? parent,
            Horizon? horizon = null
        )
        {
            var account = new Account
            {
                Id = new AccountId(Guid.CreateVersion7()),
                Code = code,
                Name = name,
                AccountType = type,
                CurrencyCode = Eur,
                IsPostable = postable,
                IsLiquid = liquid,
                // Mirror the create-time default (ADR-0030): illiquid money is Long-term, liquid is
                // Short-term unless a caller pins it (e.g. the Savings account → Medium-term).
                Horizon = horizon ?? (liquid ? Horizon.ShortTerm : Horizon.LongTerm),
                ParentAccountId = parent,
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _accounts.Add(account);
            return account;
        }

        private Counterparty Counterparty(string name)
        {
            var counterparty = new Counterparty
            {
                Id = new CounterpartyId(Guid.CreateVersion7()),
                Name = name,
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _counterparties.Add(counterparty);
            return counterparty;
        }

        private Loan Loan(string name, Counterparty lender, Account interestExpense, Account parent)
        {
            var loan = new Loan
            {
                Id = new LoanId(Guid.CreateVersion7()),
                Name = name,
                LenderCounterpartyId = lender.Id,
                InterestExpenseAccountId = interestExpense.Id,
                ParentAccountId = parent.Id,
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _loans.Add(loan);
            return loan;
        }

        private LoanPart LoanPart(
            Loan loan,
            string label,
            LoanRepaymentType repaymentType,
            DateOnly startDate,
            DateOnly endDate,
            Account account
        )
        {
            var part = new LoanPart
            {
                Id = new LoanPartId(Guid.CreateVersion7()),
                LoanId = loan.Id,
                Label = label,
                RepaymentType = repaymentType,
                StartDate = startDate,
                EndDate = endDate,
                AccountId = account.Id,
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _loanParts.Add(part);
            return part;
        }

        private void RatePeriod(
            LoanPart part,
            DateOnly effectiveDate,
            decimal annualRatePercent,
            DateOnly? fixedUntil
        ) =>
            _loanPartRatePeriods.Add(
                new LoanPartRatePeriod
                {
                    Id = new LoanPartRatePeriodId(Guid.CreateVersion7()),
                    LoanPartId = part.Id,
                    EffectiveDate = effectiveDate,
                    AnnualRatePercent = annualRatePercent,
                    FixedUntil = fixedUntil,
                    CreatedAt = _structuralCreatedAt,
                    UpdatedAt = _structuralCreatedAt,
                }
            );

        // A counterparty-owned bank account (ADR-0010): the other side's IBAN, no own Account.
        private void CounterpartyBankAccount(Counterparty counterparty, string iban) =>
            _bankAccounts.Add(
                new BankAccount
                {
                    Id = new BankAccountId(Guid.CreateVersion7()),
                    Type = BankAccountType.Current,
                    Iban = iban,
                    CounterpartyId = counterparty.Id,
                    CreatedAt = _structuralCreatedAt,
                    UpdatedAt = _structuralCreatedAt,
                }
            );

        // A construction deposit's statement account (ADR-0037): a Savings account keyed by the
        // loan number, since the deposit has no IBAN.
        private BankAccount DepositBankAccount(Account owner, string accountNumber, string bankName)
        {
            var bankAccount = new BankAccount
            {
                Id = new BankAccountId(Guid.CreateVersion7()),
                Type = BankAccountType.Savings,
                AccountNumber = accountNumber,
                CurrencyCode = Eur,
                AccountId = owner.Id,
                BankName = bankName,
                AccountHolderName = "Developer",
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _bankAccounts.Add(bankAccount);
            return bankAccount;
        }

        private BankAccount BankAccount(Account owner, BankAccountType type, string iban)
        {
            var bankAccount = new BankAccount
            {
                Id = new BankAccountId(Guid.CreateVersion7()),
                Type = type,
                Iban = iban,
                CurrencyCode = Eur,
                AccountId = owner.Id,
                BankName = "ABN AMRO",
                AccountHolderName = "Developer",
                CreatedAt = _structuralCreatedAt,
                UpdatedAt = _structuralCreatedAt,
            };
            _bankAccounts.Add(bankAccount);
            return bankAccount;
        }

        private void OnDay(DateOnly monthStart, int day, Action<DateOnly> action)
        {
            var date = monthStart.AddDays(day - 1);
            if (date <= _today)
                action(date);
        }

        private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

        private static DateTime Utc(DateOnly date) =>
            new(date.Year, date.Month, date.Day, 0, 0, 0, DateTimeKind.Utc);

        // 64-char uppercase hex, matching the fixed-length CHAR(64) RowHash column.
        private static string Hash(string value) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
