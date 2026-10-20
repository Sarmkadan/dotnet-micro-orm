# Exception Hierarchy

The `DotnetMicroOrm.Exceptions` namespace defines a structured exception hierarchy for the library. All exceptions inherit from `DotnetMicroOrmException`, which itself extends `System.Exception`.

## Class Diagram

```
System.Exception
  └── DotnetMicroOrmException          (ErrorCode, ErrorContext, WithContext)
        ├── OrmException               (database/mapping/query errors)
        │     ├── DatabaseConnectionException   [sealed, DB_CONNECTION_ERROR]
        │     ├── EntityMappingException        [sealed, ENTITY_MAPPING_ERROR]
        │     ├── QueryExecutionException       [sealed, QUERY_EXECUTION_ERROR]
        │     ├── EntityValidationException     [sealed, ENTITY_VALIDATION_ERROR]
        │     └── ConcurrencyException          [sealed, CONCURRENCY_CONFLICT]
        ├── ValidationException         [sealed, VALIDATION_ERROR]
        └── ConfigurationException      [sealed, CONFIGURATION_ERROR]
```

## DotnetMicroOrmException

Base exception for all library errors. Defined in `src/Exceptions/DotnetMicroOrmException.cs`.

- **ErrorCode** (`string?`) - machine-readable error code for programmatic handling.
- **ErrorContext** (`Dictionary<string, object>?`) - arbitrary diagnostic key-value pairs.
- **WithContext(key, value)** - fluent method to attach context; returns the same instance.
- **ToString()** - includes the error code and context entries in the output.

Thrown directly when a general library error occurs that does not fit a more specific subclass.

## OrmException

Inherits `DotnetMicroOrmException`. Defined in `src/Exceptions/OrmException.cs`. Serves as the base for all ORM-layer errors (database, mapping, query, entity validation, concurrency). Re-declares `WithContext` with covariant return (`OrmException`).

### DatabaseConnectionException

Sealed. Error code: `DB_CONNECTION_ERROR`.

- **IsTransient** (`bool`) - indicates whether the failure is transient (timeout, deadlock, throttling) and safe to retry. Consulted by `ConnectionRetryPolicy`.
- Constructor validates that `message` is not null or empty (`ArgumentException.ThrowIfNullOrEmpty`).

Thrown when a database connection attempt fails.

### EntityMappingException

Sealed. Error code: `ENTITY_MAPPING_ERROR`.

- Optionally stores the failing property name in `ErrorContext["Property"]`.

Thrown when mapping a database row to an entity fails (e.g., type mismatch, missing column).

### QueryExecutionException

Sealed. Error code: `QUERY_EXECUTION_ERROR`.

- Optionally stores the SQL text in `ErrorContext["Query"]`.

Thrown when a SQL query fails at execution time.

### EntityValidationException

Sealed. Error code: `ENTITY_VALIDATION_ERROR`.

- **ValidationErrors** (`List<string>`) - individual validation failure messages.

Thrown when an entity fails validation rules before a database operation.

### ConcurrencyException

Sealed. Error code: `CONCURRENCY_CONFLICT`.

- Optionally stores the conflicting entity key in `ErrorContext["EntityKey"]`.

Thrown when an optimistic concurrency conflict is detected (e.g., stale row version).

## ValidationException

Inherits `DotnetMicroOrmException` directly (not `OrmException`). Error code: `VALIDATION_ERROR`. Defined in `src/Exceptions/ValidationException.cs`.

- **ValidationErrors** (`List<string>`) - individual validation failure messages.

Thrown when general input or entity validation fails outside the ORM layer.

## ConfigurationException

Inherits `DotnetMicroOrmException` directly. Error code: `CONFIGURATION_ERROR`. Defined in `src/Exceptions/ConfigurationException.cs`.

Thrown when the library detects a configuration problem, such as a missing connection string or invalid options.

## Helper Classes

### DotnetMicroOrmExceptionExtensions

Static extension methods for `DotnetMicroOrmException` (`src/Exceptions/DotnetMicroOrmExceptionExtensions.cs`):

- **WithContexts(contexts)** - adds multiple context entries at once.
- **GetContextValue\<T\>(key)** - retrieves a typed value from `ErrorContext`, returning `default` on miss or type mismatch.
- **ToDetailedString()** - produces a string with the base `ToString()` output plus all context entries.

### OrmExceptionValidation

Static extension methods for `OrmException` (`src/Exceptions/OrmExceptionValidation.cs`):

- **Validate()** - returns a list of validation problems (empty message, missing error code, empty validation-error lists, etc.).
- **IsValid()** - returns `true` when `Validate()` finds no problems.
- **EnsureValid()** - throws `ArgumentException` if invalid, listing all problems.
