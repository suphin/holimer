# Quotation excess approval regression checks

Requires .NET 10 and SQL Server LocalDB. Run from the repository root:

```powershell
dotnet run --project scripts/tests/QuotationExcessApproval/QuotationExcessApproval.csproj -p:StaticWebAssetsEnabled=false
```

The runner creates a unique `CodexQuotationExcess_<guid>` LocalDB database using the real application schema and removes it in `finally`. It does not load production connection strings or start an email sender. Notification assertions inspect the isolated outbox only.

Checks cover explicit consent, offer upper bounds, remaining quantities after previous orders, authorization, expiry, repeat approval, order totals, unchanged approved request quantity, and approval history. Both compiled Razor views are rendered to check visible errors and restored input. A minimal local HTTP host additionally checks form submission, cookie TempData and redirects. That host calls the controller directly; it does not replace the production authentication/antiforgery pipeline tests.

Add `-- --preview` to keep the local preview open for up to 15 minutes. Use its **Izole testi durdur** link for graceful shutdown and database cleanup. The preview fixture is approved by the HTTP regression check before it is displayed; its history is available through **Test kayitlarini goster**.
