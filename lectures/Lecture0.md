---
title: DECA Part 2 - Computer Architecture
subtitle: Lecture 1 - What Is An Instruction?
author: Thomas Clarke
footer: DECA2 Lecture 1
treeDir:  C:\Users\admin\OneDrive - Imperial College London\Pictures\pics-autumn23
---

<!-- treewidth=50 tree  -->


## Tracing state through a program


Unchanged registers omitted.

Each instruction reads the current state and writes one register.

<!-- colwidth=50 table1col1=50-->

---

|                          | R0 | R1 | R2 | R3 |
|--------------------------|----|----|----|----|
| Initial                  | 3  | 5  | 4  | 1  |
| `ADD R1, R0, R3`          |    | 4  |    |    |
| `SUB R3, R2, R1`          |    |    |    | 0  |
| `ADD R2, R3, R0`           |    |    | 3  |    |

