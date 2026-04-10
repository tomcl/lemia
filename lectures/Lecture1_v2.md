---
title: DECA Part 2
subtitle: Computer Architecture
author: Thomas Clarke
---

## What is computer architecture?

@@1.5*

- Practical answer: Examine in detail an Issie CPU 
- Theoretical answer: a model of what CPU hardware does
- For now: "digital hardware that executes instructions"

  ---


  <!-- colwidth=45  -->

![](figs_/slide_001.png)

## Hardware that executes instructions

<!-- Tree -->
- *Executes* - we will return to this
- Key question for now:
  - **what is an instruction?**


## Lecture 1 - Part a. Instructions are made of bits

<!-- Tree -->

Here is an example of an instruction:

```
1011001000110101
```

What does this bit pattern mean?

. . .

Nothing — until we define how to interpret it.

**Bits require interpretation to have meaning.**

## The same bits, different meanings


The same 16 bits could be:

- A number
- Two 8-bit characters
- **An instruction**
- A memory address (looking forward)

The bits do not change. The interpretation does.

## Meaning depends on structure

How can the same bits mean different things?

Split 16 bits differently: each group can have its own meaning:
@@0.5



```
10110  010  00  110101
10  1100  1000  110101
10110010 00110101
```

@@0.5
Structure = how we split bits into fields.

**Structure determines meaning.**

## Example

Four groups (*fields*) of bits:

```
[ADD | 2 | 1 | 5]
```

means: R2 := R1 + R5

Each part of the meaning comes from a different group of bits

## Instruction format

CPUs impose a structure on instruction bits:

- Each *field* has a fixed position and width.

**An instruction is a structured bit pattern.**

---

```mermaid
flowchart LR
    I["16-bit instruction"] --> OP["opcode"]
    I --> RC["rc"]
    I --> RB["rb"]
    I --> RA["ra"]
```



## Why fixed structure?



The hardware decodes the instruction in one cycle.

Fixed field positions mean:

- Simpler decode logic
- Field bits connect directly to control logic

The structure defines how the instruction is interpreted by the hardware.

## What do the fields mean?

<!-- Tree -->

- `ra`, `rb`, `rc` are not values — they are *names*
   - e.g. 3 bits in field => $2^3=8$ different names
- Names of registers: R0, R1, R2, ...
- Registers hold the current state of the computation

**Instructions operate on named stored values.**

## The Register File

How does hardware store and select named registers?

The register file provides **indexed storage**

This design allows two reads and one write per cycle.

The register file stores multiple registers. Each cycle a selected 3 can be operated on.

---

```mermaid
flowchart LR
    RA["ra (read addr A)"] --> RF["Register File"]
    RB["rb (read addr B)"] --> RF
    RC["rc (write addr)"] --> RF
    WD["write data (DIN)"] --> RF
    WE["write enable (WEN)"] --> RF
    RF --> QA["data out A "]
    RF --> QB["data out B"]
```

## Register File as indexed storage

### READ Port function

| AD2 | DOUT2 |
|-----|-------|
| k   | Rk    |


- k = 0, 1, ..., n-1.
- k indexes n registers: R0, ..., Rn-1

---

### WRITE Port function

| WEN1 | AD1 | DIN1 | Effect    |
|------|-----|------|-----------|
| 0    | —   | —    | No change |
| 1    | k   | d    | Rk ← d   |



## The register file — in Issie


A 2-register file uses components you already know:

- 2 × 16-bit registers
- 1-bit address → 2:1 MUX for each **read port**
- 1-bit address → 1:2 write decoder
- $n$-bit address → $2^n$:1 MUX etc

**The instruction fields are the address lines. They select registers**

---

![](figs_/slide_002.png)

## Instructions encode operations

<!-- colwidth=60 -->

- `ADD` — operation to perform: **opcode**
- `2` — register to write
- `1`, `5` — registers to read



**An instruction encodes:**

- an operation: ADD
- its operands: R2, R1, R5

---

```
[ADD | 2 | 1 | 5]
```

- means: R2 := R1 + R5

## Opcode and operand fields do different jobs



- **opcode** — selects *what* to compute
- **rc** — selects *where* to write
- **ra, rb** — select *what* to read

Same hardware. Fields determine specific behaviour.

---

| Opcode | rc | rb | Ra   |
|------|-----|------|-----------|
|  SUB  | 3 | 2  | 1 |
| 001  | 011 | 010  | 001   |

## Assembler



Writing binary is error-prone. We use a readable form:

```
ADD R2, R1, R5
```

is exactly equivalent to:

```
[ADD | 2 | 1 | 5]
```

**Assembler is the human-readable form of the instruction.**

## What is an instruction? Summary

<!-- Tree -->


- Bits have no meaning without interpretation
- Instructions are structured bit patterns
- Fields address the register file and select behaviour
- The register file is indexed storage — fields are the addresses


# Mid-slot break

---

## Mentimeter 1

<!-- Tree -->

**A 16-bit instruction has a 4-bit opcode and three 4-bit register fields.**

- How many different operations can it encode?
- How many registers can it name?

Think first — then we will discuss.

## What if...

- We wanted 32 registers? (More registers is better).
- We still have only 16 bits per instruction.
- How many different operations would then be possible?


# Lecture 1 Part b — What Does an Instruction Do?

## Part 1b — where we are

<!-- Tree -->

We know what an instruction is made of.

Now: what does executing an instruction *do*?

## Instructions change state

An instruction has an effect:

```
R1 = 5,  R2 = 7

ADD R3, R1, R2

→  R3 = 12
```

**Instructions modify register values.**

## Tracing state through a program


Unchanged registers left blank.

Each instruction reads the current state and writes one register.

<!-- colwidth=50 table1col1=50-->

---

|                          | R0 | R1 | R2 | R3 |
|--------------------------|----|----|----|----|
| Initially:             | 3  | 5  | 4  | 1  |
| `ADD R1, R0, R3`          |    | 4  |    |    |
| `SUB R3, R2, R1`          |    |    |    | 0  |
| `ADD R2, R3, R0`           |    |    | 3  |    |



## Defining state



The *state* of the CPU is all register values:

$$\text{state} = (R0,\; R1,\; R2,\; \ldots,\; Rn-1)$$

Before the instruction: one state.
After: a new state.

We will extend this later to computer data memory etc.

## Instruction as transformation

<!-- Tree -->

An instruction is a function on state:

$$\text{state}' = f_{\text{instruction}}(\text{state})$$

- Input: current register values
- Output: new register values
- The function is determined by the instruction

**Every instruction is a state transformation.**

## Locality



Most instructions change **only one** register:

```
ADD R3, R1, R2
```

- R1, R2: read, unchanged
- R3: updated
- everything else: untouched

The transformation is *local*. What does this remind you of?

## Bits select behaviour

How do instruction bits produce different behaviour?

- opcode → ALU operation `ADD` (e.g. 3 bits code 8 operations)
- ra, rb → read addresses
- rc → write address

---

```mermaid
flowchart LR
    INST["[ADD | 3 | 1 | 2]"] --> DEC["decode"]
    DEC --> ALU["ALU: ADD"]
    DEC --> RF1["read R1, R2"]
    DEC --> RF2["write R3"]
```



## The Datapath

<!-- Tree -->

The hardware that computes state' from state is the **datapath**:

$$R1,\; R2 \;\to\; \text{ALU} \;\to\; \text{result} \;\to\; R3$$

The datapath is the physical realisation of:

$$f_{\text{instruction}}(\text{state}) = \text{state}'$$

Lecture 3 examines the datapath in detail.

## A program is a sequence



One instruction transforms state once.

A program is a sequence:

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

The output of each instruction is the input to the next.

This is the pattern you are building in the transition lab.

## The Instruction Set Architecture (ISA)

<!-- Tree treewidth = 25  -->

We now have an abstract description of the machine:

- The set of instructions and their formats
- The effect of each instruction on state
- How they are applied over time

This is the **Instruction Set Architecture** — the ISA.

The ISA is a *contract* between programmer and hardware.

We will return to this and sharpen it.

## A CPU and FSMs



In Autumn: FSMs have hard-wired state transitions.

A CPU looks similar but differs in one key way:

- The transition function is *supplied by the instruction*
- The instruction is data — it can change at runtime

The programmer specifies the transitions. The hardware executes them.

Mathematically a CPU is an FSM. Architecturally, who specifies the transitions — and when — is completely different.

## Instruction memory



Instructions are stored in **instruction memory**.

The CPU fetches one instruction per cycle.

EEP1 keeps instruction memory and data memory separate — the **Harvard architecture**.

Lecture 4 covers how instruction memory fetch works in detail. 

For now: **instruction memory delivers one instruction per cycle**.

## Lecture 1 Part 1b — summary

<!-- Tree -->

- An instruction is a state transformation
- The datapath implements the transformation in hardware
- A program is a sequence of transformations
- The ISA is the contract describing this abstractly
- EEP1 is Harvard: separate instruction and data memory

## Mentimeter 2

<!-- Tree -->

**The ISA is a contract between programmer and hardware.**

- What would it mean to *change* the ISA?
- Who would be affected, and how?

Think first — then we will discuss.
