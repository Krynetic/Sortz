```
______    _                          _   _          ____             _          ______
\ \ \ \  | | ___ __ _   _ _ __   ___| |_(_) ___    / ___|  ___  _ __| |_ ____  / / / /
 \ \ \ \ | |/ / '__| | | | '_ \ / _ \ __| |/ __|   \___ \ / _ \| '__| __|_  / / / / /
 / / / / |   <| |  | |_| | | | |  __/ |_| | (__     ___) | (_) | |  | |_ / /  \ \ \ \
/_/_/_/  |_|\_\_|   \__, |_| |_|\___|\__|_|\___|   |____/ \___/|_|   \__/___|  \_\_\_\
                    |___/
```

*The* **fastest** .NET sorting library currently!

Ultra-high-performance, in-place sorting for .NET lists and spans. Sortz uses **hardware-accelerated** sorting networks, radix sorting and specialized primitive algorithms, with comparison-based fallbacks for other types and custom comparers.

As used by **[Krynetic Database](https://krynetic.com/)** ([Docs](https://github.com/Krynetic/Database-Documentation), [Releases](https://github.com/Krynetic/Database-Releases/)), the database which not just stores, but also acts - where performance is **key**!

## Performance

Sortz ranks **#1 in every measured workload** against the **.NET built-in**, [**YamSort**](https://www.nuget.org/packages/YamSort), [**Celerity.Sorting**](https://www.nuget.org/packages/Celerity.Sorting/), [**HPCsharp**](https://www.nuget.org/packages/HPCsharp), [**Anoprsst**](https://www.nuget.org/packages/Anoprsst) and [**SortingNetworks**](https://www.nuget.org/packages/SortingNetworks).

- [Sorting library comparison — November 28, 2026](https://github.com/Krynetic/Sortz/actions/runs/46199386340).
- [Built-in .NET benchmarks — November 28, 2026](https://github.com/Krynetic/Sortz/actions/runs/46199263106).

Sortz wins **100% of 288 head-to-head comparisons** and achieves a **7.16× geometric-mean speedup over .NET `List<T>.Sort()`** in the competitor suite. In the broader .NET benchmark suite, Sortz wins **252/252 workloads**, with a **10.60× geometric-mean speedup**.  
Zero managed allocation was reported for all 48 Sortz measurements in the competitor suite.

---

### Competitor comparison

| Competitor               | Sortz wins | Speedup | Peak speedup |
| ------------------------ | ---------: | ------: | -----------: |
| .NET `List<T>.Sort()`    |      48/48 |   7.16× |       43.07× |
| YamSort                  |      48/48 |   8.92× |       48.82× |
| Celerity.Sorting         |      48/48 |  11.86× |       81.70× |
| HPCsharp                 |      48/48 |  15.79× |      100.23× |
| Anoprsst                 |      48/48 |   4.37× |       28.96× |
| SortingNetworksMergeSort |      48/48 |  11.45× |       56.92× |

Sortz wins **288/288 head-to-head comparisons (100%)**, up from the previous README's 275/288 (95.5%). Across all seven implementations, Sortz has the lowest reported mean in **48/48 workloads**


| Input pattern | Fastest of seven | vs .NET | vs YamSort | vs Celerity | vs HPCsharp | vs Anoprsst | vs SortingNetworks |
| ------------- | ---------------: | ------: | ---------: | ----------: | ----------: | ----------: | -----------------: |
| Random        |            12/12 |   4.02× |      8.03× |       3.75× |       5.32× |       3.45× |              5.39× |
| Ascending     |            12/12 |  14.37× |      7.64× |      25.81× |      43.48× |       8.24× |             19.99× |
| Descending    |            12/12 |  14.96× |     17.76× |      27.51× |      33.23× |       5.75× |             20.71× |
| NearlySorted  |            12/12 |   3.03× |      5.81× |       7.42× |       8.09× |       2.23× |              7.71× |

---

The comparison covers `int`, `long`, `double` and ordinal `string`, with 128, 1,024 and 10,000 elements across four input patterns (336 timed benchmark cases).

- SortingNetworksMergeSort combines generated sorting networks with a full-array merge adapter; its timings include merging and scratch allocation. It is not a standalone general-purpose SortingNetworks API.
- Anoprsst may use parallel sorting on larger inputs.

This is a measured suite-wide ranking, not a universal fastest-library guarantee. See the [latest comparison timings](https://github.com/Krynetic/Sortz/actions/runs/46199386340) and [historical benchmark documentation](docs/benchmarks.md#competitor-comparison).

### Broader type coverage — random inputs

**Up to 45.96× faster than `List<T>.Sort()`, with a 4.77× geometric-mean speedup excluding `bool`**. Including `bool`, the random-input suite achieves a **5.49× geometric-mean speedup**, peaking at **217.21×**.

Across all four input patterns, Sortz wins **252/252 workloads**, with a **10.60× geometric-mean speedup** and a peak of **272.72×** (including `bool`). All 848 unit tests passed in the [benchmark workflow](https://github.com/Krynetic/Sortz/actions/runs/46199263106).


| Type             | 128 elements | 1,024 elements | 10,000 elements |
| ---------------- | -----------: | -------------: | --------------: |
| bool             |       39.90× |         88.42× |         217.21× |
| byte             |        3.57× |          6.48× |          44.37× |
| sbyte            |        4.27× |          6.98× |          45.96× |
| char             |        6.39× |          5.96× |          13.96× |
| short            |        5.73× |          5.63× |          13.93× |
| ushort           |        5.48× |          5.55× |          13.78× |
| int              |        2.19× |          2.29× |           6.91× |
| uint             |        3.98× |          2.43× |           7.09× |
| long             |        2.31× |          2.17× |           7.58× |
| ulong            |        2.19× |          2.35× |           7.50× |
| Int128           |        1.72× |          2.35× |           7.53× |
| UInt128          |        1.29× |          1.89× |           7.37× |
| nint             |        2.42× |          2.40× |           7.84× |
| nuint            |        2.20× |          2.34× |           7.51× |
| Half             |        6.57× |          6.77× |          20.70× |
| float            |        2.06× |          2.59× |           9.67× |
| double           |        2.57× |          1.89× |          10.10× |
| decimal          |        1.70× |          2.52× |           7.74× |
| string (ordinal) |        3.47× |          4.15× |          11.62× |
| string (culture) |        8.08× |         11.92× |          21.16× |
| object benchmark |        1.12× |          1.27× |           3.03× |


Speedups are **(competitor mean)** / **(Sortz mean)** (higher is better); geometric means weight each workload equally.  
Workflows tested commit [`933fe02`](https://github.com/Krynetic/Sortz/commit/933fe0211f79e300639b84acc5f517158fdc37fb) on **AMD Ryzen 9 7900X, Ubuntu 24.04.5, .NET 11, BenchmarkDotNet 0.16.0-preview.2**.  

See the [full competitor timings](https://github.com/Krynetic/Sortz/actions/runs/46199386340), [complete .NET benchmark timings](https://github.com/Krynetic/Sortz/actions/runs/46199263106) and [historical results and methodology](docs/benchmarks.md).

### Performance engineering

- Adaptive, type- and input-aware dispatch: specialized numeric paths, generic comparison fallbacks and ordered-input detection.
- SIMD sorting networks and runtime hardware detection, including AVX-512 on supported x64 processors.
- Counting, bucket and radix sorting for suitable primitive types; compact projected keys and collision handling for wider values.
- Specialized ordinal string prefix sorting and culture-aware sort-key caching within a sort.
- In-place list and span APIs; stack-allocated scratch buffers for smaller inputs and pooled arrays for larger workloads. Zero reported managed allocations in the comparison does not mean zero scratch memory or allocation-free cold starts.
- No runtime package dependencies.

## Installation

Targets **.NET 8**, **.NET 9**, **.NET 10** and **.NET 11**. Sortz has no additional runtime package dependencies.  
**No target for .NET 7 and below exist** due non-existent hardware acceleration possible.

| Target    | Sorting implementation                                                            |
| --------- | --------------------------------------------------------------------------------- |
| `net11.0` | Full optimized implementation; all published benchmarks run on this target.       |
| `net10.0` | Same optimized implementation, including runtime-selected SIMD.                   |
| `net9.0`  | Same optimized implementation, including runtime-selected SIMD.                   |
| `net8.0`  | Same optimized implementation, including runtime-selected SIMD and radix sorting. |


NuGet selects the most compatible assembly. All three targets share the same sorting source code.  
Published performance results are measured on .NET 11 only; performance may differ across runtimes.

Package is **available** on [NuGet](https://www.nuget.org/packages/Krynetic.Sortz):

```sh
dotnet add package Krynetic.Sortz
```

Or reference the library project directly when working from the repository.

## **Quick start**

```csharp
using Krynetic.Sortz;

List<int> values = [5, 1, 4, 2, 3];
Sortz.Sort(values);

// [1, 2, 3, 4, 5]
```

Alternatively, use the extension method:

```csharp
values.Sortz();
```

---

### **Arrays**

Sort arrays directly without converting them to spans.

```csharp
int[] numbers = [9, 3, 7, 1];
Sortz.Sort(numbers);
```

### **Spans**

Sort spans, stack-allocated buffers and array slices in place.

```csharp
Span<int> buffer = stackalloc int[] { 8, 4, 2, 6 };
Sortz.Sort(buffer);

int[] numbers = [9, 3, 7, 1];

// Sort only a range of an array.
Sortz.Sort(numbers.AsSpan(1, 2));
```

### **Memory**

Sort memory regions directly, including sliced memory.

```csharp
int[] numbers = [9, 3, 7, 1];

Memory<int> memory = numbers.AsMemory();
Sortz.Sort(memory);

// Sort only a portion of the memory.
Sortz.Sort(memory.Slice(1, 2));
```

### **Array segments**

Sort a segment of an array while leaving elements outside the segment unchanged.

```csharp
int[] numbers = [9, 3, 7, 1];

ArraySegment<int> segment = new(numbers, 1, 2);
Sortz.Sort(segment);

// [9, 3, 7, 1]
```

### **Memory owners**

Sort memory exposed by an `IMemoryOwner<T>` directly, including pooled memory.

```csharp
using System.Buffers;
using Krynetic.Sortz;

using IMemoryOwner<int> owner = MemoryPool<int>.Shared.Rent(4);

Span<int> values = owner.Memory.Span;
values.Fill(0);

values[0] = 9;
values[1] = 3;
values[2] = 7;
values[3] = 1;

// Sort the entire exposed memory region.
Sortz.Sort(owner);

// Alternatively, sort only the requested elements.
Sortz.Sort(owner.Memory[..4]);
```

Sortz does not dispose the memory owner or transfer ownership. Note that a memory pool may return a larger memory region than requested.

### **Custom comparers and descending order**

All sorting overloads support custom comparers.

```csharp
List<int> values = [5, 1, 4, 2, 3];

Sortz.Sort(values, Comparer<int>.Create(static (a, b) => b.CompareTo(a)));

// [5, 4, 3, 2, 1]
```

### **Strings**

```csharp
string[] names = ["Charlie", "Alice", "Bob"];

// Default comparison (culture-sensitive for strings).
Sortz.Sort(names);

// Ordinal comparison.
Sortz.Sort(names, StringComparer.Ordinal);

// Case-insensitive ordinal comparison.
Sortz.Sort(names, StringComparer.OrdinalIgnoreCase);
```

### **Custom types**

```csharp
List<Product> products = [new("Keyboard", 129), new("Mouse", 49)];

Sortz.Sort(products, Comparer<Product>.Create(
    static (a, b) => a.Price.CompareTo(b.Price)));

record Product(string Name, decimal Price);
```

## **API**

All sorting operations are performed **in place**. When no comparer is specified, `Comparer<T>.Default` is used.

### **Static methods**

Provided by `Krynetic.Sortz.Sortz`.

| API                                                               | Description                                                                                   |
| ----------------------------------------------------------------- | --------------------------------------------------------------------------------------------- |
| `Sort<T>(T[] array, IComparer<T>? comparer = null)`               | Sorts an array in place.                                                                      |
| `Sort<T>(List<T> list, IComparer<T>? comparer = null)`            | Sorts a list in place.                                                                        |
| `Sort<T>(Span<T> values, IComparer<T>? comparer = null)`          | Sorts a span, including stack-allocated buffers and array slices.                             |
| `Sort<T>(Memory<T> memory, IComparer<T>? comparer = null)`        | Sorts a memory region in place.                                                               |
| `Sort<T>(ArraySegment<T> segment, IComparer<T>? comparer = null)` | Sorts an array segment without modifying elements outside it.                                 |
| `Sort<T>(IMemoryOwner<T> owner, IComparer<T>? comparer = null)`   | Sorts the entire exposed memory region without transferring ownership or disposing the owner. |

### **Extension methods**

Provided by `Krynetic.Sortz.SortzExtensions`.

| API                              | Description                                      |
| -------------------------------- | ------------------------------------------------ |
| `array.Sortz(comparer = null)`   | Sorts an array in place.                         |
| `list.Sortz(comparer = null)`    | Sorts a list in place.                           |
| `span.Sortz(comparer = null)`    | Sorts a span in place.                           |
| `memory.Sortz(comparer = null)`  | Sorts a memory region in place.                  |
| `segment.Sortz(comparer = null)` | Sorts an array segment in place.                 |
| `owner.Sortz(comparer = null)`   | Sorts the entire exposed memory region in place. |

All overloads forward to the same highly optimized span-based sorting implementation without copying the underlying collection.

*The extension method table assumes `SortzExtensions` exposes matching overloads for all six supported types.*


When no comparer is supplied, sorting uses `Comparer<T>.Default`. Specialized paths are selected automatically when compatible with the type, comparer, input and hardware. Arbitrary comparers use comparison-based sorting.

## Behavior

- Sorts in place; temporary scratch storage may be used internally.
- Sorting is not guaranteed to be stable.
- Supports standard numeric primitives, strings and other comparable types.
- SIMD acceleration is selected at runtime, with fallbacks on unsupported hardware.
- Do not modify a list or its backing storage concurrently while sorting.

## Build and test

```sh
dotnet build Krynetic.Sortz.sln -c Release
dotnet test Krynetic.Sortz.Tests/Krynetic.Sortz.Tests.csproj -c Release
```

## Run benchmarks

From the repository root, using the .NET 11 SDK (both benchmark projects target .NET 11 only):

```sh
dotnet run -c Release -f net11.0 --project Krynetic.Sortz.Benchmarks -- --filter '*SortBenchmarks*' --exporters json
```

For the direct competitor comparison:

```sh
dotnet run -c Release -f net11.0 --project Krynetic.Sortz.Comparison -- --filter '*ComparisonBenchmarks*' --exporters json
```

To discover available benchmarks, select individual types, or locate reports, see [benchmark documentation](docs/benchmarks.md).

Maintainers: see [packaging and publishing](docs/publishing.md).
