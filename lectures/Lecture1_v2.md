---
title: "DECA Spring — Lecture 1"
subtitle: "What is an Instruction?"
author: "Thomas Clarke"
---

# Part 1a — What is an Instruction Made Of?

## Where we are going

<!-- Tree -->

This term we answer one question, repeatedly, at increasing depth:

**What is an instruction?**

- Today: what an instruction is made of
- Next: what an instruction does
- Later: how instructions are fetched and sequenced

## Hardware executes instructions

<!-- Tree -->

A provisional answer to: *what is computer architecture?*

> Hardware that executes instructions.

We will return to this and sharpen it.

For now — what is an instruction made of?

## Concept 1 — Bits have no inherent meaning

What does this bit pattern mean?

```
1011001000110101
```

. . .

Nothing — until we decide how to interpret it.

**Bits require interpretation to have meaning.**

## The same bits, different meanings

<!-- Tree -->

The same 16 bits could be:

- A number
- Two 8-bit characters
- An instruction
- A memory address

The bits do not change. The interpretation does.

## Concept 2 — Meaning depends on structure

How can the same bits mean different things?

Split the same 16 bits differently:

```
10110  010  00  110101
10  1100  1000  110101
```

**Structure defines meaning.**

## Concept 3 — Instruction format

CPUs impose a fixed structure on instruction bits:

```mermaid
flowchart LR
    I["16-bit instruction"] --> OP["opcode"]
    I --> RD["rd"]
    I --> RS["rs"]
    I --> RT["rt"]
```

Each field has a fixed position and width.

**An instruction is a structured bit pattern.**

## Why fixed structure?

<!-- Tree -->

The hardware decodes the instruction in one cycle.

Fixed field positions mean:

- No searching
- No ambiguity
- Field bits connect directly to control logic

The structure is a contract between instruction and hardware.

## Concept 4 — Registers as state

What do the fields refer to?

- `rd`, `rs`, `rt` are not values — they are *names*
- Names of registers: R0, R1, R2, ...
- Registers hold the current state of the computation

**Instructions operate on named stored values.**

## The register file — abstract

How does hardware store and select named registers?

```mermaid
flowchart LR
    RS["rs (read addr A)"] --> RF["Register File"]
    RT["rt (read addr B)"] --> RF
    RD["rd (write addr)"] --> RF
    WD["write data"] --> RF
    WE["write enable"] --> RF
    RF --> QA["data out A"]
    RF --> QB["data out B"]
```

Two reads and one write per cycle.

## The register file — in Issie

<!-- Tree -->

A 2-register file uses components you already know:

- 2 × 16-bit registers
- 1-bit address → 2:1 MUX for each read port
- 1-bit address → 1:2 decoder for write enable

**The instruction fields are the address and select lines.**

*[Issie screenshot: annotated 2-register file]*

## Concept 5 — Instructions encode operations

```
[ADD | 2 | 1 | 5]
```

means: R2 := R1 + R5

- `ADD` — operation to perform
- `2` — register to write
- `1`, `5` — registers to read

**An instruction encodes an operation and its operands.**

## opcode and fields do different jobs

<!-- Tree -->

- **opcode** — selects *what* to compute
- **rd** — selects *where* to write
- **rs, rt** — select *what* to read

Same hardware. Different instruction. Different behaviour.

## Concept 6 — Assembler

<!-- Tree -->

Writing binary is error-prone. We use a readable form:

```
ADD R2, R1, R5
```

is exactly equivalent to:

```
[ADD | 2 | 1 | 5]
```

**Assembler is the human-readable form of the instruction.**

## Part 1a — summary

<!-- Tree -->

- Bits have no meaning without interpretation
- Instructions are structured bit patterns
- Fields address the register file and select behaviour
- The register file is indexed storage — fields are the addresses

---

# Mid-slot break

---

## Mentimeter 1

<!-- Tree -->

**A 16-bit instruction has a 4-bit opcode and three 4-bit register fields.**

- How many different operations can it encode?
- How many registers can it name?

Think first — then we will discuss.

---

# Part 1b — What Does an Instruction Do?

## Part 1b — where we are

<!-- Tree -->

We know what an instruction is made of.

Now: what does executing an instruction *do*?

## Concept 7 — Instructions change state

An instruction has an effect:

```
R1 = 5,  R2 = 7
ADD R3, R1, R2
→  R3 = 12
```

**Instructions modify register values.**

## Concept 8 — Defining state

<!-- Tree -->

The *state* of the CPU is all register values:

$$\text{state} = (R0,\; R1,\; R2,\; \ldots,\; Rn)$$

Before the instruction: one state.
After: a new state.

Most of the state is unchanged by any single instruction.

## Concept 9 — Instruction as transformation

An instruction is a function on state:

$$\text{state}' = f_{\text{instruction}}(\text{state})$$

- Input: current register values
- Output: new register values
- The function is determined by the instruction

**Every instruction is a state transformation.**

## Locality

<!-- Tree -->

Most instructions change only one register:

```
ADD R3, R1, R2
```

- R1, R2: read, unchanged
- R3: updated
- everything else: untouched

The transformation is *local*.

## Concept 10 — Bits select behaviour

How do instruction bits produce different behaviour?

```mermaid
flowchart LR
    INST["[ADD | 3 | 1 | 2]"] --> DEC["decode"]
    DEC --> ALU["ALU: ADD"]
    DEC --> RF1["read R1, R2"]
    DEC --> RF2["write R3"]
```

- opcode → ALU operation
- rs, rt → read addresses
- rd → write address

## Concept 11 — The datapath

<!-- Tree -->

The hardware that computes state' from state is the **datapath**:

$$R1,\; R2 \;\to\; \text{ALU} \;\to\; \text{result} \;\to\; R3$$

The datapath is the physical realisation of:

$$f_{\text{instruction}}(\text{state}) = \text{state}'$$

Lecture 3 examines the datapath in detail.

## Concept 12 — A program is a sequence

<!-- Tree -->

One instruction transforms state once.

A program is a sequence:

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

The output of each instruction is the input to the next.

This is the pattern you are building in the transition lab.

## Concept 13 — The ISA

<!-- Tree -->

We now have an abstract description of the machine:

- The set of instructions and their formats
- The effect of each instruction on state
- How they are applied over time

This is the **Instruction Set Architecture** — the ISA.

The ISA is a *contract* between programmer and hardware.

We will return to this and sharpen it.

## Concept 14 — A CPU and FSMs

<!-- Tree -->

In Autumn: FSMs have hard-wired state transitions.

A CPU looks similar but differs in one key way:

- The transition function is *supplied by the instruction*
- The instruction is data — it can change at runtime

The programmer specifies the transitions. The hardware executes them.

Mathematically a CPU is an FSM. Architecturally, who specifies the transitions — and when — is completely different.

## Concept 15 — Instruction memory

<!-- Tree -->

Instructions are stored in **instruction memory**.

The CPU fetches one instruction per cycle.

EEP1 keeps instruction memory and data memory separate — the **Harvard architecture**.

Lecture 4 covers how fetch works in detail.

For now: instruction memory delivers one instruction per cycle.

## Part 1b — summary

<!-- Tree -->

- An instruction is a state transformation
- The datapath implements the transformation in hardware
- A program is a sequence of transformations
- The ISA is the contract describing this abstractly
- EEP1 is Harvard: separate instruction and data memory

---

## Mentimeter 2

<!-- Tree -->

**The ISA is a contract between programmer and hardware.**

- What would it mean to *change* the ISA?
- Who would be affected, and how?

Think first — then we will discuss.
