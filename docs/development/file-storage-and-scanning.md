# File Storage And Malware Scanning

StarterTemplate provides one private object storage abstraction and one malware scanner for every feature that keeps uploaded files. Products use these instead of building their own. KYC evidence is the first consumer.

## Contracts

| Contract | Location | Purpose |
| --- | --- | --- |
| `IObjectStorage` | `ST.Application/Contracts/Interfaces/Common` | Save, open (null when missing) and delete private objects by opaque key. |
| `IFileScanner` | `ST.Application/Contracts/Interfaces/Common` | Scan a stream with a caller-supplied byte bound. |
| `FileScanResult`, `FileScanVerdict` | `ST.Application/Contracts/Interfaces/Common` | Verdict (`Clean`, `Unsafe`, `Blocked`, `Unavailable`), engine, definitions version/time and a stable reason code. |

Only `Clean` clears a file. `Unavailable` means try again later; it is never treated as clean. A scanner outage, timeout, stale or changed definitions, or a stream over the bound all produce `Unavailable`.

## Implementations

| Type | Location | Notes |
| --- | --- | --- |
| `LocalObjectStorage` | `ST.Infrastructure/Contracts/Implementations/Common/Storage` | Development only. A private folder outside the web root; rooted, `..` and out-of-root keys are refused; writes land through a temporary file. |
| `BlobObjectStorage` | same | Azurite (connection string) or Azure Blob (container URI and managed identity). Creates the container private and refuses one that allows public access. Objects are stored with `no-store` caching. |
| `ObjectStorageFactory` | same | Creates the store for an `ObjectStorageLocation` (settings section name, `ObjectStorageProvider`, container, connection string or container URI, local root, network timeout). Missing settings throw `IOException`, which background processors treat as an unavailable dependency. |
| `ClamAvFileScanner` | `ST.Infrastructure/Contracts/Implementations/Common/Scanning` | clamd `INSTREAM` over TCP, optionally TLS. Checks definitions are present, not future-dated, within `MaxDefinitionsAgeHours`, and unchanged across the scan. Encrypted and over-limit alerts map to `Blocked`. |

`IFileScanner` is registered as a singleton and `ObjectStorageFactory` as a singleton in `AddSharedInfrastructure`.

## Configuration

The scanner has its own section; each store keeps the settings of the feature that owns it.

```json
"FileScanning": {
  "Provider": "ClamAv",
  "Host": "localhost",
  "Port": 13315,
  "UseTls": false,
  "TimeoutSeconds": 30,
  "MaxDefinitionsAgeHours": 72
}
```

Environment variables use `FileScanning__Host`, `FileScanning__Port` and so on. Native hosts use the loopback port from `CLAMAV_HOST_PORT` (set in user-secrets by `scripts/setup-local-platform.ps1`); Docker, DigitalOcean and Azure point at the private `clamav:3310` service or the scanner's private IP.

These keys used to live in `KycDocumentSafety`. That section now holds only the KYC queue (`LeaseSeconds`, `PollSeconds`, `BatchSize`, `MaxAttempts`). The API refuses to start while `KycDocumentSafety:Provider`, `Host`, `Port`, `UseTls`, `TimeoutSeconds` or `MaxDefinitionsAgeHours` is still set, so an old value is never silently ignored. Re-run `scripts/setup-local-platform.ps1` (it moves the local user-secrets) or rename the keys in the runtime's configuration.

## Adding a store to a feature

1. Declare a feature marker in Application: `public interface IInvoiceAttachmentStorage : IObjectStorage;`.
2. Give the feature's settings `Provider`, `ContainerName`, `ConnectionString`, `ContainerUri` and, if Local is allowed, `LocalRootPath`. Validate the provider at startup with `ObjectStorageFactory.TryParseProvider`.
3. In Infrastructure, implement the marker by delegating to `ObjectStorageFactory.Create(new ObjectStorageLocation("<Section>", provider, containerName, ...))`, created lazily so a misconfigured store fails on use rather than at injection.
4. Scan uploads with `IFileScanner.ScanAsync(stream, maxBytes, cancellationToken)` before making them available. Keep the original quarantined until a `Clean` result for the exact bytes, persist the verdict, engine and definitions, and retry `Unavailable` with a bounded lease and backoff (see the KYC processor).
5. Serve files only through permission-protected API endpoints. Never return blob URLs.

## KYC evidence

`IKycDocumentStorage` derives from `IObjectStorage`. `BlobKycDocumentStorage` uses `BlobObjectStorage` for save, open and delete and keeps the KYC-only lifecycle (erasure ledger, version purge, orphan listing), which needs blob versions; KYC storage therefore supports Azurite and Azure Blob only. `KycDocumentSafetyProcessor` scans through `IFileScanner` with `KycDocuments:MaxFileBytes` as the bound. Quarantine, checksum-bound spooling, leases, retries and clean-only download are unchanged; see [account admission and KYC safety](account-admission-and-kyc-safety.md).

## Profile pictures

Profile pictures keep `IProfilePictureStorage`. They persist provider-specific URIs (absolute blob URIs, relative local paths, S3 URLs), support S3 and return content types on read, so moving them onto `IObjectStorage` would change stored data and behaviour. Revisit only with a data migration.

## Adopting this in a product

A product that already built its own storage or scanner swaps to these types when it is levelled with StarterTemplate:

- LlanEd: replace `LE.Application.Contracts.Interfaces.Common.IObjectStorage`, `IFileScanner`, `FileScanResult`, `FileScanVerdict` and the Infrastructure `BlobObjectStorage`, `LocalObjectStorage`, `ObjectStorageProvider`, `ClamAvFileScanner`, `ClamAvConnection` with the StarterTemplate types (the contracts have the same shape). `IntakeScriptStorage` builds an `ObjectStorageLocation` from `IntakeScripts` settings; `IIntakeScriptStorage` derives from `IObjectStorage`. Drop the KYC scanner wrapper, register nothing extra for scanning, and move `KycDocumentSafety` scanner keys to `FileScanning`.
- LlanPharm: replace `ClamAvDocumentScanner`, `ClamAvEndpoint`, `ClamAvResult` and `ClamAvVerdict` with `IFileScanner`. `PrescriptionEvidenceScanner` calls `IFileScanner.ScanAsync(content, PrescriptionEvidenceLimits.MaxBytes, ...)` and maps `Clean` to Clean, `Unsafe`/`Blocked` to Blocked and `Unavailable` to RetryRequired; its own Host/Port/TLS/timeout settings move to `FileScanning` (keep `ScannerEnabled` if still needed). Move `KycDocumentSafety` scanner keys to `FileScanning`.
- Any product: delete the product copy of `ClamAvKycDocumentScanner`, `IKycDocumentScanner`, `KycScanResult` and `KycScanVerdict`.

## Tests

- Unit: `FileScannerProtocolTests` (clamd protocol, verdict mapping, freshness, changed definitions, byte bound, outage), `LocalObjectStorageTests`, `ObjectStorageFactoryTests`, `FileScanningSettingsTests`, `KycPrivateSpoolTests`.
- Integration: `BlobObjectStorageTests` against Azurite (round trip, private container, refusal of a public container) and the KYC suites against Azurite and a real ClamAV container.
