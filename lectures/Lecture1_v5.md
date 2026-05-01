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

- Names of registers e.g.: R0, R1, R2, ...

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
    RF --> QA["data out A"]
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

## Fields drive hardware

<!-- colwidth=45 -->

**Instruction fields become real signals.**

Each field of the instruction word lands on a different part of the hardware. The register file makes the names physical.

The opcode goes elsewhere — we will see where in L3.

---

```mermaid
flowchart LR
    INSTR["Instruction word<br/>opcode | rc | rb | ra"]
    INSTR -->|"opcode"| ALU["to ALU<br/>(L3)"]
    INSTR -->|"rc"| WP["write port"]
    INSTR -->|"ra"| RPA["read port A"]
    INSTR -->|"rb"| RPB["read port B"]
    WP --> RF["Register File"]
    RPA --> RF
    RPB --> RF
    RF --> DA["data out A"]
    RF --> DB["data out B"]
```

## Fields encode different things

<!-- colwidth=65 -->

- **opcode** — selects *what* to compute
- **rc** — selects *where* to write
- **ra, rb** — select *what* to read

This example shows a 3 bit opcode, rather than the 2 bit code previously.

The sizes of instruction fields depend on the specific architecture. In labs you will study a specific 16 bit instruction and see a concrete example of this.

---

| Opcode | rc | rb | ra   |
|------|-----|------|-----------|
|  SUB  | 3 | 2  | 1 |
| 001  | 011 | 010  | 001   |

## How are operations encoded?

<!-- colwidth=80 -->

We have been saying the opcode, a field in the instruction, can have values: `ADD`, `SUB`.

These are coded from the available values. For example, with a 2-bit opcode we have
4 possible operations. With an $n$-bit opcode, there are $2^n$ operations. 

We can choose arbitrarily which bit pattern codes which operation. This choice is shown in an opcode table. If there are more codes than required operations the remaining codes are not used.

This is the same problem you studied in Autumn as FSM **state assignment**.



---

| Opcode | operation |
|------|-----|
|  00 | ADD |
| 01  | SUB |
| 10 | ? |
| 11 | ? |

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

In assembler the opcode field always comes first.


## Instruction Terminology

<!-- textfontsize=20 -->

In the examples we have seen:

- The opcode field determines the operation
- A number of fields, e.g. ra, rb, rc, determine where the data is stored
- We call ra, rb, rc fields **operands** because they specify data.
- In this example
  - rc is a **write** operand
  - ra, rb are **read** operands.

---

- `ADD R2, R1, R0`
  - Is a three operand instruction: `rc`=R2, `rb`=R1, `ra`=R0
  - Here R1, R0 are read, R2 is written.
  - The order of the operands is determined by the assembler convention.
  - It may be different from the order of operand fields in the instruction.


## Part a summary

<!-- Tree -->


* Bits need interpretation
* Structure creates meaning
* Fields select operations and registers
* Register file makes names physical
* Assembler = human readable notation for instructions



# Mid-slot break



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

Each instruction sees the state left by the previous instruction.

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

<!-- colwidth=60 -->

The instruction's fields drive different hardware paths.

In the diagram "decode" will be discussed next lecture when we look at how
instructions control hardware. The "ALU" performs the operation selected by the opcode. We will return to it later.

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




## Instruction memory


Instructions must be stored somewhere.

The CPU fetches instructions from **instruction memory**.

The word size of the instruction memory determines the number of bits available for instructions.

We will cover its implementation using a RAM or ROM in lecture 5.

For now instructions come from a block called "Instruction memory" where they are stored.

## Storage beyond registers

- Registers are limited in number
- How do computers store large amounts of data?
- Answer **data memory**, and special instructions that read and write it
  - We will cover this in Lecture 5
  - We will also see then that reading and writing data memory provides a way to get data in and out of the CPU in computer systems.
- For now: 
  - Data memory is a separate block that can be accessed from the datapath.
  - Hold that: details later.


## Harvard Architecture

<!-- colwidth=75 textfontsize=18 -->

The EEP1 COU studied in labs keeps separate:

* instruction memory
* data memory


This is the **Harvard architecture**. In a Harvard architecture the CPU tells a separate instruction memory which instruction is required. The instruction bits come out of the instruction unit and are then used by the datapath.

In the next lecture you will see how sequences of instructions, stored in the instruction unit, are executed.



---

![](figs_/slide_003.png)


## Part b summary

<!-- Tree -->

* Execution = state transformation
* Program = sequence of transformations
* Datapath = hardware stores registers and computes new state from old
* Instruction memory = source of instructions

## Mentimeter 2

<!-- Tree -->

The set of instructions and their defined behaviour is called the Instruction Set Architecture (ISA) — we'll formalise this in L2.

If we **change the ISA**:

* who is affected?
* software?
* hardware?
* both?

Think first.
