# Product Importer

A Windows desktop tool that bulk-imports product master data from Excel/CSV spreadsheets into **Comarch ERP XL**: product cards, attributes, OEM cross-reference codes and product photos. It offers interactive column mapping, row-by-row validation and an exportable result report.

The workflow: prepare a spreadsheet (e.g. one received from a supplier), map its columns once, check it, and import thousands of rows in one go.

![Product cards import](docs/screenshots/product-cards.png)

## Features

- **Four import types** in one app: product cards, attributes, OEM codes and photos.
- **Excel without Office.** Reads `.xlsx`, `.xlsm`, `.xls`, `.xlsb` and `.csv`, and writes Excel reports.
- **Column mapping in the grid header.** Every source column gets a searchable field picker.
  - Columns are mapped automatically by header name. Matching uses aliases and ignores diacritics, so both English and legacy Polish headers work.
  - Each target field can be used only once. A dependent field appears only after its prerequisite is mapped (e.g. *Photo 2* after *Photo 1*).
  - Fields that need per-row options get checkbox columns next to them (e.g. *B2B / API* visibility for each photo).
- **Mapping templates.** Mappings are saved and loaded as JSON. Templates from the previous WinForms version still load.
- **Validation before import.** A dry run checks every row against the database. Each row gets `OK / Warning / Error / Skipped`, and the cells at fault are highlighted.
- **Fast, cancellable imports.** Progress is reported and an import can be cancelled at any time. Grid virtualization and throttled UI updates keep the UI responsive on files with 10k+ rows.
- **Report export.** The grid, statuses and messages are saved to an Excel file for review or audit.
- **Photo pipeline.** Images are downloaded from URLs or file shares with bounded parallel prefetching, size and type checks and timeouts, then stored as ERP attachments.

## Screenshots

| Attributes | OEM codes |
|---|---|
| ![Attributes import](docs/screenshots/attributes.png) | ![OEM codes import](docs/screenshots/oem-codes.png) |

| Photos |
|---|
| ![Photos import](docs/screenshots/photos.png) |

> The screenshots show fictional demo data.

## Tech stack

| Area | Technology |
|---|---|
| Runtime | .NET 10, C# (latest), nullable reference types, warnings as errors, `latest-recommended` analyzers |
| UI | WPF, [WPF-UI](https://github.com/lepoco/wpfui) (Fluent design, dark theme) |
| Architecture | MVVM ([CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) source generators), `Microsoft.Extensions` DI, options and configuration |
| Data access | Microsoft.Data.SqlClient + Dapper, parameterized queries only, batched look-ups |
| ERP integration | Comarch ERP XL API (`cdn_api`, 32-bit) behind an `IXlApi` abstraction |
| Spreadsheets | ExcelDataReader (read), ClosedXML (reports) |
| Tests | xUnit v3: unit tests plus integration tests against a dedicated test database |

## Architecture

```
src/
  ProductImporter.Core     UI-free domain and infrastructure
    Import/                one import service per import type, built on a shared
                           ImportServiceBase: Prepare -> Validate -> Import, per-row outcomes
    Data/                  SQL repositories (Dapper), batching helpers
    Spreadsheet/           sheet reader and Excel report writer
    Photos/                image downloader and uploader with bounded prefetching
    Text/                  value parsing and text normalization helpers
    Xl/IXlApi.cs           abstraction over the ERP API (faked in tests)
  ProductImporter.App      WPF shell
    ViewModels/            ImportViewModelBase holds the shared workflow: file loading,
                           mapping, validation/import runs, templates and reports
    Controls/              reusable import workspace, dynamic grid columns, field picker
    Xl/                    ERP session/login and the real IXlApi implementation
tests/
  ProductImporter.Tests    unit tests and integration tests (with a fake ERP API)
```

Design decisions:

- **One workflow, four imports.** Each import type only declares its fields and implements `Prepare / ValidateRow / ImportRow`. Mapping, validation, progress, cancellation, reporting and templates are shared code.
- **Validation and import use the same rules.** The import runs exactly the checks the user saw in the dry run.
- **Bulk reads, row-level writes.** Look-up data (existing codes, suppliers, attribute classes, languages) is loaded once per run, in batches. The ERP API has to run on the UI thread, so it is called only where it is required. Plain card fields are written by SQL in a single statement per row.
- **Testable ERP boundary.** The native 32-bit ERP API sits behind `IXlApi`, so the import logic is tested without a running ERP client.
- **Safe integration tests.** They refuse to run against a database that isn't marked as a test database, and they restore the data they change.

## Getting started

Requirements: Windows, the .NET 10 SDK, the Comarch ERP XL client and SQL Server access to an ERP XL database.

1. Copy `cdn_api20231.net.dll` from your ERP XL installation into [`lib/`](lib/README.md). This proprietary assembly is not part of the repository.
2. Create `src/ProductImporter.App/appsettings.local.json` from `appsettings.local.example.json` and fill in the SQL connection string. The file is git-ignored.
3. Adjust `appsettings.json` if needed (`ProductImporter:CompanyGid`, the ERP API version, photo download limits).
4. Run:

```powershell
dotnet run --project src/ProductImporter.App
```

The app opens the standard ERP XL login window and takes the database name from the ERP session.

### Tests

```powershell
dotnet test tests/ProductImporter.Tests --filter "FullyQualifiedName~.Unit."
```

The unit tests need neither the ERP client nor a database. The integration tests (`.Integration.`) need a configured test database and are skipped when none is available.
