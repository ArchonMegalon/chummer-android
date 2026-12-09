Run with `dotnet run --project tests/Chummer.Android.Sr5RccInventory.Tests`.

This reuses the bounded projection harness from `sr5-rcc-inventory-integration1606`.
It compiles the actual inventory renderer and EN/DE/ES resource manager/resources
against exact selected Core record declarations and a minimal label host.
It verifies stable copy numbers, original presentation order, empty inventories,
blocked copies, localized labels and a linear bound on source-inventory visits
for 64 identical consoles/programs. It grants no action authority and does not
replace a native Android smoke test or a Core transaction/cost test.
