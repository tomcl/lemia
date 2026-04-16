---
title: DECA Part 2 - Computer Architecture
subtitle: Lecture 1 - What Is An Instruction?
author: Thomas Clarke
footer: DECA2 Lecture 1
treeDir:  C:\Users\admin\OneDrive - Imperial College London\Pictures\pics-autumn23
---

<!-- treewidth=50 tree  -->

## Introduction

- This Term we will build on last Term's Digital Electronics
- Studying Computer Architecture practices three new skills:
  - Analyse and design larger digital systems: e.g. CPUs
  - See how software is implemented by hardware
  - Work with systems when some components are not fully specified

## What is computer architecture?

- Practical answer: Examine in detail an Issie CPU 
  - Labs
- Theoretical answer: a model of what CPU hardware does
  - These lectures


  ---


  <!-- colwidth=45  -->

![](figs_/slide_001.png)

## "Hardware that executes instructions"

<!-- Tree -->
- Computer architecture is the CPU hardware that executes instructions
- *Executes* - we will return to this
- Key question for now:
  - **what is an instruction?**


# Lecture 1 - Part a. Instructions are made of bits

<!-- Tree -->

## Raw bits

Here is an example of an instruction:

```
1011001000110101
```

What does this mean?

. . .

Nothing — until we define how to interpret it.

**Bits require interpretation to have meaning.**

## The same bits, different meanings


The same 16 bits could represent:

- A number
- Two 8-bit characters
- **An instruction**
- A memory address (looking forward)

The bits do not change. 

The interpretation does.

## Meaning depends on structure

The same bits can be split into *fields* in different ways. Each has its own interpretation.

@@1
```
10110  010  00  110101
10  1100  1000  110101
10110010 00110101
```
@@1

**Structure determines meaning.**

## Example

Four groups (*fields*) of bits:

```
 00   010  001  101
[ADD | 2  | 1  | 5 ]
```

means: R2 := R1 + R5

Each field contributes part of the meaning.


## Why fixed fields?

The hardware must decode instructions quickly.

Fixed field positions mean:

* simpler logic
* faster decoding
* fields can connect directly to control circuitry

The structure is not arbitrary - it is dictated by wiring.

**CPUs impose structure on instruction bits.**


## Instruction format

**An instruction is a structured bit pattern.**

---

```mermaid
flowchart LR
    I["16-bit instruction"] --> OP["opcode"]
    I --> RC["rc"]
    I --> RB["rb"]
    I --> RA["ra"]
```


## What do the fields mean?


- `opcode` selects the operation
- `ra`, `rb`, `rc` are not values — they are *names* (indices):
   - e.g. 3 bits in field => $2^3=8$ different names

- Names of registers e.g. : R0, R1, R2, ...

**Instructions operate on named stored values.**

## Registers need hardware

The CPU must store many named registers.

Each cycle it typically needs to:

* read two registers
* write one register

This structure is the **register file**.

## The Register File

- address
- numeric name (e.g. 0-7)
- ra (read addr )= 3 -> data out A = R3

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

### READ Ports

| AD2 | DOUT2 |
|-----|-------|
| k   | Rk    |


- k = 0, 1, ..., $n$-1.
- k indexes $n$ registers: R0, ..., R$n$-1

---

### WRITE Port

| WEN1 | AD1 | DIN1 | Effect    |
|------|-----|------|-----------|
| 0    | —   | —    | No change |
| 1    | k   | d    | Rk ← d   |





## A Register File implementation


A small register file can be built from components you already know:

* registers
* multiplexers
* decoders

You can see the components implementing a single read port, and a write port.

---

![](figs_/slide_002.png)

## Key connection

**Instruction fields become real signals.**

* `ra` selects one register
* `rb` selects another
* `rc` selects destination register

The instruction controls hardware.

## Opcode and operand fields encode different things

- **opcode** — selects *what* to compute
- **rc** — selects *where* to write
- **ra, rb** — select *what* to read

---

| Opcode | rc | rb | Ra   |
|------|-----|------|-----------|
|  SUB  | 3 | 2  | 1 |
| 001  | 011 | 010  | 001   |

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











## Part a summary

<!-- Tree -->


* Bits need interpretation
* Structure creates meaning
* Fields select operations and registers
* Register file makes names physical



# Mid-slot break

---

## Mentimeter 1

<!-- Tree -->

**A 16-bit instruction has a 4-bit opcode and three 4-bit register fields.**

- How many different operations can it encode?
- How many registers can it name?

Think first.

## What if...

Suppose we wanted **32 registers**.

Still only 16 bits per instruction.

What tradeoff would we face?

# Mid-slot break
<!-- tree -->


## Lecture 1 Part b — What Does an Instruction Do?

We now know what instructions **are**.

What does executing one **do**?

**New Question**

<!-- Tree -->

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

## Defining state

The **state** of the CPU is all current register values:

```text
state = (R0, R1, R2, ..., Rn-1)
```

At one moment: one state.

After execution: a new state.

## Instruction as transformation

<!-- tree -->


$\text{state}' = f_\text{instruction}(\text{state})$

* input: current state
* output: next state
* the instruction determines the function

**Every instruction is a state transformation.**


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

## Locality

<!-- tree treewidth=28 -->

Most instructions change only a small part of the state.

```text
ADD R3,R1,R2
```

* R1, R2 read only
* R3 updated
* most of machine unchanged

This is surprisingly restrictive.

**Later we ask: can architectures do more per instruction?**



## Bits select behaviour

How do bits produce different effects?

* opcode selects operation
* `ra`, `rb` choose inputs
* `rc` chooses destination

---

```mermaid
flowchart LR
    INST["[ADD | 3 | 1 | 2]"] --> DEC["decode"]
    DEC --> ALU["ALU: ADD"]
    DEC --> RF1["read R1,R2"]
    DEC --> RF2["write R3"]
```

## The datapath


The hardware that computes new state from old state is the **datapath**:

$$R1,\; R2 \;\to\; \text{ALU} \;\to\; \text{result} \;\to\; R3$$

Physical hardware realises the transformation.

Lecture 3 will examine a concrete datapath in detail.

## Executing multiple instructions: a program

One instruction transforms state once.

A program is a sequence:

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

The output of each instruction is the input to the next.

This is the pattern you are building in the transition lab.

## The Instruction Set Architecture (ISA)

<!-- Tree treewidth = 25  -->

**Software - the instructions executing**

What software sees:

* available instructions
* registers
* instruction behaviour
* programmer-visible machine model

Different hardware designs can implement the same ISA.



## ISA = contract

**The ISA is the contract between software and hardware.**

Programs rely on the ISA.

Hardware must preserve it.

---

Programmer: what does this instruction mean?

[ADD | 3  | 1 | 2 ]

Hardware: what hardware blocks are needed to implement it?


## Instruction memory



Instructions must be stored somewhere.

The CPU fetches instructions from **instruction memory**.

EEP1 keeps:

* instruction memory
* data memory

separate.

This is the **Harvard architecture**.

---

![](figs_/slide_003.png)


## Lecture 1 Part 1b — summary

<!-- Tree -->

* Instruction = structured bits
* Execution = state transformation
* Program = sequence of transformations
* ISA = contract between software and hardware

## Mentimeter 2

<!-- Tree -->

If we **change the ISA**:

* who is affected?
* software?
* hardware?
* both?

Think first.
