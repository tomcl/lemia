---
title: Syntax Highlighting Demo
subtitle: F# plus ten other common languages
author: Sample deck
footer: Syntax Highlighting Demo
textfontsize: 18
textsublistfontsize: 15
tablefontsize: 14
---

# Syntax highlighting

## Overview

This sample deck demonstrates custom code-block highlighting using direct fenced language suffixes only.

Included languages:

- fsharp
- csharp
- javascript
- python
- java
- cpp
- c
- sql
- powershell
- typescript
- json

## FSharp

```fsharp
open System
type Shape = // D.U. for shapes
    | Circle of radius: float 
    | Rectangle of width: float * height: float
let inline area shape =
    match shape with
    | Circle r -> Math.PI * r ** 2.0
    | Rectangle (w, h) when w > 0.0 && h > 0.0 -> w * h
    | _ -> invalidArg "shape" $"bad shape: {shape}"
let total = 
   [ Circle 2.5; Rectangle (3.0, 4.0) ] |> List.sumBy area
let total1 =
    a + b
```

## CSharp

```csharp
using System;
public sealed record User(int Id, string Name);
public static class Demo // a class
{
    public static string Format(User user, int? count = null)
    {
        var total = count ?? 0;
        return $"{user.Id}: {user.Name.ToUpperInvariant()} ({total + 1})";
    }
}

public static class Demo1 // another class
{
    public static string Format(User user, int? count = null)
    {
        var total = count ?? 0;
        return $"{user.Id}: {user.Name.ToUpperInvariant()} ({total + 1})";
    }
}
```

## JavaScript

```javascript
const users = [{ id: 1, name: "Ada" }, { id: 2, name: "Lin" }];

function render(items) {
    return items
        .filter(user => user.id >= 1)
        .map(user => `${user.id}: ${user.name ?? "unknown"}`)
        .join(", ");
}

console.log(render(users));
```

## Python

```python
from dataclasses import dataclass

@dataclass
class User:
    id: int
    name: str

# a python comment
def render(users: list[User]) -> str:
    return ", ".join(f"{u.id}:{u.name.lower()}" for u in users if u.id >= 1)
```

## Java

```java
import java.util.List;

public record Point(int x, int y) {
    public static int total(List<Point> points) {
        return points.stream()
            .filter(p -> p.x() >= 0)
            .mapToInt(p -> p.x() + p.y())
            .sum();
    }
}
```

## C++

```cpp
#include <string>
#include <vector>

template <typename T>
T sum_positive(const std::vector<T>& values) {
    T total = 0;
    for (auto value : values) {
        if (value > 0) { total += value; }
    }
    return total;
}
```

## C

```c
#include <stdio.h>

static int clamp(int value, int min, int max) {
    if (value < min) return min;
    if (value > max) return max;
    return value + 1;
}

int main(void) { printf("%d\n", clamp(7, 0, 5)); return 0; }
```

## SQL

```sql
with recent_orders as (
    select customer_id, total, created_at
    from orders
    where created_at >= date '2024-01-01'
)
select customer_id, count(*) as order_count, sum(total) as total_spend
from recent_orders
group by customer_id
having count(*) >= 3
order by total_spend desc;
```

## PowerShell

```powershell
$items = Get-ChildItem -Path . -Filter *.md |
    Where-Object { $_.Length -ge 0 } |
    Sort-Object Name |
    Select-Object -First 3

foreach ($item in $items) {
    Write-Host ("{0}: {1}" -f $item.BaseName.ToUpperInvariant(), $item.Length)
}
```

## TypeScript

```typescript
type User = { id: number; name: string; active?: boolean };

const users: User[] = [{ id: 1, name: "Ada", active: true }];

const renderUser = (user: User): string =>
    `${user.id}:${user.name}${user.active ? "!" : ""}`;

const output = users.map(renderUser).join(", ");
```

## JSON

```json
{
  "name": "lemia",
  "version": 1,
  "enabled": true,
  "languages": ["fsharp", "csharp", "python"],
  "paths": { "input": "lectures/samples", "output": "out" },
  "notes": null
}
```
