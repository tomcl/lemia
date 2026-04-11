
---
title: DECA Part 2
subtitle: Computer Architecture
author: Thomas Clarke
---

## What is computer architecture?

- Practical answer: understanding a real CPU in detail
- Theoretical answer: a model of hardware that executes instructions
- Today: begin with one question:

**What is an instruction?**

---

<!-- colwidth=45 -->

![](figs_/slide_001.png)

## Hardware that executes instructions

- *Executes* — we will return to this later

For now:

**What is an instruction?**

---

# Lecture 1 Part a — Instructions are made of bits

---

## Raw bits

```text
1011001000110101
````

What does this mean?

. . .

Nothing — until we define how to interpret it.

**Bits require interpretation to have meaning.**

---

## The same bits, different meanings

The same 16 bits could represent:

* a number
* two 8-bit characters
* a memory address
* **an instruction**

The bits do not change.

The interpretation does.

---

## Meaning depends on structure

The same bits can be split into fields in different ways:

```text
10110  010  00  110101
10  1100  1000  110101
10110010 00110101
```

**Structure determines meaning.**

---

## Example of structured bits

```text
[ADD | 2 | 1 | 5]
```

means:

```text
R2 := R1 + R5
```

Each field contributes part of the meaning.

---

## Why fixed fields?

The hardware must decode instructions quickly.

Fixed field positions mean:

* simpler logic
* faster decoding
* fields can connect directly to control circuitry

**CPUs impose structure on instruction bits.**

---

## Instruction format

```mermaid
flowchart LR
    I["16-bit instruction"] --> OP["opcode"]
    I --> RC["rc"]
    I --> RB["rb"]
    I --> RA["ra"]
```

An instruction is a **structured bit pattern**.

---

## What do the fields mean?

* `opcode` selects the operation
* `ra`, `rb`, `rc` are not values

They are **names** (indices):

* R0, R1, R2, ...

Registers hold the current stored values of the computation.

---

## Registers need hardware

The CPU must store many named registers.

Each cycle it typically needs to:

* read two registers
* write one register

This structure is the **register file**.

---

## The Register File

```mermaid
flowchart LR
    RA["ra (read addr A)"] --> RF["Register File"]
    RB["rb (read addr B)"] --> RF
    RC["rc (write addr)"] --> RF
    WD["write data"] --> RF
    WE["write enable"] --> RF
    RF --> QA["data out A"]
    RF --> QB["data out B"]
```

---

## Register file as indexed storage

### Read ports

| Address | Output |
| ------- | ------ |
| k       | Rk     |

### Write port

| Enable | Address | Data | Effect    |
| ------ | ------- | ---- | --------- |
| 0      | —       | —    | no change |
| 1      | k       | d    | Rk := d   |

Instruction fields provide these addresses.

---

## Inside the register file

A small register file can be built from components you already know:

* registers
* multiplexers
* decoders

This is built from Autumn-term material.

---

![](figs_/slide_002.png)

## Key connection

**Instruction fields become real signals.**

* `ra` selects one register
* `rb` selects another
* `rc` selects destination register

The instruction controls hardware.

---

## Assembler notation

Instead of binary, humans write:

```text
ADD R2, R1, R5
```

This is equivalent to:

```text
[ADD | 2 | 1 | 5]
```

Assembler is the readable form of instructions.

---

## Part a summary

* Bits need interpretation
* Structure creates meaning
* Fields select operations and registers
* Register file makes names physical

---

## Mentimeter 1

A 16-bit instruction has:

* 4-bit opcode
* three 4-bit register fields

How many different:

* operations?
* registers?

Think first.

---

## What if...

Suppose we wanted **32 registers**.

Still only 16 bits per instruction.

What tradeoff would we face?

---

# Mid-slot break

---

# Lecture 1 Part b — What does an instruction do?

---

## New question

We now know what instructions **are**.

What does executing one **do**?

---

## Example execution

Before:

```text
R1 = 5
R2 = 7
```

Instruction:

```text
ADD R3, R1, R2
```

After:

```text
R3 = 12
```

Instructions change stored values.

---

## Defining state

The **state** of the CPU is all current register values:

```text
state = (R0, R1, R2, ..., Rn-1)
```

At one moment: one state.

After execution: a new state.

---

## Instruction as transformation

```text
state' = f_instruction(state)
```

* input: current state
* output: next state
* the instruction determines the function

**Every instruction is a state transformation.**

---

## Tracing state through a program

Unchanged registers omitted.

| Step           | R0 | R1 | R2 | R3 |
| -------------- | -- | -- | -- | -- |
| Initial        | 3  | 5  | 4  | 1  |
| `ADD R1,R0,R3` |    | 4  |    |    |
| `SUB R3,R2,R1` |    |    |    | 0  |
| `ADD R2,R3,R0` |    |    | 3  |    |

---

## Locality

Most instructions change only a small part of the state.

```text
ADD R3,R1,R2
```

* R1, R2 read only
* R3 updated
* most of machine unchanged

This is surprisingly restrictive.

**Later we ask: can architectures do more per instruction?**

---

## Bits select behaviour

How do bits produce different effects?

* opcode selects operation
* `ra`, `rb` choose inputs
* `rc` chooses destination

```mermaid
flowchart LR
    INST["[ADD | 3 | 1 | 2]"] --> DEC["decode"]
    DEC --> ALU["ALU: ADD"]
    DEC --> RF1["read R1,R2"]
    DEC --> RF2["write R3"]
```

---

## The datapath

The hardware that computes new state from old state is the **datapath**.

```text
R1, R2 -> ALU -> result -> R3
```

Physical hardware realises the transformation.

---

## A program is a sequence

```text
state(n+1) = f_instr[n](state(n))
```

Each instruction uses the result of the previous one.

This is the same pattern used in the transition lab.

---

## The Instruction Set Architecture (ISA)

What software sees:

* available instructions
* registers
* instruction behaviour
* programmer-visible machine model

Different hardware designs can implement the same ISA.

---

## ISA = contract

**The ISA is the contract between software and hardware.**

Programs rely on the ISA.

Hardware must preserve it.

---

## Instruction memory

Instructions must be stored somewhere.

The CPU fetches instructions from **instruction memory**.

EEP1 keeps:

* instruction memory
* data memory

separate.

This is the **Harvard architecture**.

---

## Lecture 1 summary

* Instruction = structured bits
* Execution = state transformation
* Program = sequence of transformations
* ISA = contract between software and hardware

---

## Mentimeter 2

If we **change the ISA**:

* who is affected?
* software?
* hardware?
* both?

Think first.

```
```
