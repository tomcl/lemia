---
title: "DECA Spring — Lecture 1"
subtitle: "What is an Instruction?"
author: "Thomas Clarke"
---

# Part 1a — What is an Instruction Made Of?

## Where we are going

<!-- Tree -->

This term we will answer one question, repeatedly, at increasing depth:

**What is an instruction?**

- Today: what an instruction *is made of*
- Next: what an instruction *does*
- Later: how instructions are *fetched, sequenced, and controlled*

Every concept this term connects back to this question.

## Hardware executes instructions

<!-- Tree -->

A provisional answer to: *what is computer architecture?*

> Hardware that executes instructions.

We will return to this definition and sharpen it.

For now — what is an instruction made of?

## Concept 1 — Bits have no inherent meaning

What does this bit pattern mean?

```
1011001000110101
```

. . .

Nothing — until we decide how to interpret it.

**Bits require interpretation to have meaning.**

## Concept 1 — the same bits, different meanings

<!-- Tree -->

The same 16 bits could be:

- A number
- Two 8-bit numbers
- An instruction
- A pixel colour
- A memory address

The bits do not change. The interpretation does.

## Concept 2 — Meaning depends on structure

How can the same bits mean different things?

```
1011 0010 0011 0101
```

Split differently:

```
10110  010  00  110101
10  1100  1000  110101
```

**Structure defines meaning.**

## Concept 3 — Instruction format

<!-- Tree -->

CPUs impose a fixed structure on instruction bits.

```mermaid
flowchart LR
    I["16-bit instruction"] --> OP["opcode"]
    I --> RD["rd"]
    I --> RS["rs"]
    I --> RT["rt"]
```

Each *field* has a fixed position and width.

**An instruction is a structured bit pattern.**

## Concept 3 — Why fixed structure?

<!-- Tree -->

The hardware must decode the instruction in one cycle.

Fixed field positions mean:

- No searching
- No ambiguity
- Wires connect directly to field bits

The structure is a contract between the instruction and the hardware.

## Concept 4 — Registers as state

What do the fields refer to?

- `rd`, `rs`, `rt` are not values — they are *names*
- Names of registers: R0, R1, R2, ...
- Registers hold the current state of the computation

**Instructions operate on named stored values.**

## Concept 4 — The register file

How does hardware store and select named registers?

- The register file is indexed storage
- Instruction fields are the addresses
- Two reads and one write per cycle


```mermaid
flowchart LR
    A["read address (rs)"] --> RF["Register File"]
    B["read address (rt)"] --> RF
    RF --> QA["data out A"]
    RF --> QB["data out B"]
    WA["write address (rd)"] --> RF
    WD["write data"] --> RF
    WE["write enable"] --> RF
```


## Concept 4 — Inside the register file

<!-- Tree -->

A register file with 4 registers is just:

- Four registers (D flip-flop arrays)
- A MUX selecting which register to read
- Write-enable logic selecting which register to update

The instruction fields *are* the select lines.

You have built all these components. The register file combines them.

## Concept 5 — Instructions encode operations

```
[ADD | 2 | 1 | 5]
```

means:

> R2 := R1 + R5

- `ADD` — the operation to perform
- `2` — which register receives the result
- `1`, `5` — which registers supply the inputs

**An instruction encodes an operation and its operands.**

## Concept 5 — opcode selects function, fields select operands

<!-- Tree -->

The opcode and the fields do different jobs:

- **opcode** — selects *what* to compute
- **rd** — selects *where* to write the result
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

The assembler translates one to the other.

**Assembler is the human-readable form of the instruction.**

---

# Mid-slot break

---

## 💬 Mentimeter 1

<!-- Tree -->

**Question for discussion:**

> A 16-bit instruction has a 4-bit opcode and three 4-bit register fields.
> How many different operations can it encode?
> How many registers can it name?

Think first — then we will discuss.

---

# Part 1b — What Does an Instruction Do?

## Where we are in Part 1b

<!-- Tree -->

We know what an instruction is made of.

Now: what does executing an instruction *do*?

## Concept 7 — Instructions change state

An instruction is not just a pattern — it has an *effect*.

Example:

```
R1 = 5,  R2 = 7
ADD R3, R1, R2
→ R3 = 12
```

**Instructions modify register values.**

## Concept 8 — Defining state

<!-- Tree -->

The *state* of the CPU is the collection of all register values:

```
state = (R0, R1, R2, ..., Rn)
```

Before the instruction: one state.  
After the instruction: a new state.

Most of the state is *unchanged* by any single instruction.

## Concept 9 — Instruction as transformation

An instruction is a function:

$$
\text{state}' = f_{\text{instruction}}(\text{state})
$$

- Input: current register values
- Output: new register values
- The function is determined by the instruction fields

**Every instruction is a state transformation.**

## Concept 9 — Locality

<!-- Tree -->

Most instructions change only one register.

```
ADD R3, R1, R2
```

- R1, R2: read but unchanged
- R3: updated
- R0, R4, R5, ...: untouched

The transformation is *local* — it affects a small part of state.

## Concept 10 — Bits select behaviour

How do the instruction bits produce different behaviour?

- opcode → selects the ALU operation
- rs, rt → select register file read addresses
- rd → selects register file write address

```mermaid
flowchart LR
    INST["[ADD | 3 | 1 | 2]"] --> DEC["decode"]
    DEC --> ALU["ALU: perform ADD"]
    DEC --> RF1["read R1, R2"]
    DEC --> RF2["write R3"]
```

## Concept 11 — The datapath implements the function

<!-- Tree -->

The hardware that computes state' from state is called the **datapath**.

```
R1, R2 → ALU → result → R3
```

The datapath is the physical realisation of:

$$f_{\text{instruction}}(\text{state}) = \text{state}'$$

We will look closely at the datapath in Lecture 3.

## Concept 12 — A program is a sequence of transformations

<!-- Tree -->

One instruction transforms state once.

A program is a sequence of instructions:

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

- Each instruction applies its function
- The result becomes the input to the next
- Computation accumulates across cycles

This is the same pattern you built in the transition lab.

## Concept 13 — The ISA

<!-- Tree -->

We now have an abstract description of the machine:

- The set of instructions
- Their effect on state
- How they are applied over time

This is the **Instruction Set Architecture** — the ISA.

The ISA is a *contract*:

- The programmer writes to the ISA
- The hardware implements it
- Neither side needs to know the other's details

We will return to this and sharpen it later in the term.

## Concept 14 — A CPU is not an FSM (carefully stated)

<!-- Tree -->

In Autumn you learned FSMs — fixed state transitions, fixed next-state logic.

A CPU looks similar but is fundamentally different:

- An FSM has hard-wired transitions
- A CPU's transitions are *determined by the instruction*
- The instruction is data — it can change

The programmer supplies the transition function at runtime.

In the strict mathematical sense a CPU *is* an FSM — its state includes all registers. What changes is *who specifies the transitions* and *when*.

## Concept 15 — Memory (a note)

<!-- Tree -->

We have described instructions as if they simply arrive.

Where do they come from?

- Instructions are stored in **instruction memory**
- The CPU fetches one instruction per cycle
- EEP1 keeps instruction memory and data memory *separate*

This is the **Harvard architecture** — two distinct memory spaces.

We will see how instruction fetch works in Lecture 4.  
For now: treat instruction memory as a component that delivers one instruction per cycle.

## What we have established

<!-- Tree -->

- Bits have no meaning without interpretation
- Instructions are structured bit patterns
- Fields address the register file and select ALU behaviour
- An instruction is a state transformation
- A program is a sequence of such transformations
- The ISA is the contract describing this abstractly

**Next lecture: how the datapath implements this in hardware.**

---

## 💬 Mentimeter 2

<!-- Tree -->

**Question for reflection:**

> We said the ISA is a contract between programmer and hardware.
>
> What would it mean to *change* the ISA?  
> Who would be affected, and how?

Think first — then we will discuss.
