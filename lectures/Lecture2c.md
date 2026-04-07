---
title: "DECA Spring — Lecture 2"
subtitle: "From Instruction Fields to Execution Over Time"
author: "Thomas Clarke"
---

# Part 2a — From Instruction Fields to Behaviour

## Where we are

<!-- Tree -->

Last week we established:

- An instruction is a structured bit pattern
- Fields address the register file and select behaviour
- An instruction is a state transformation

$$\text{state}' = f_{\text{instruction}}(\text{state})$$

This week: how does hardware *implement* that function?

And then: how does it apply it *repeatedly*?

## You have just built this

<!-- Tree -->

In the transition lab you built circuits where:

- combinational logic computes a function of stored values
- a register captures the result
- the next cycle begins

That is exactly the pattern inside a CPU.

The difference: in a CPU the *instruction fields* determine which function is computed.

## Concept 13 — One machine, many instructions

Do we need different hardware for each instruction?

```
R3 := R1 + R2
R3 := R1 - R2
R3 := R1
```

These are three different operations — but we have one machine.

**A single datapath can implement many operations.**

The hardware must be able to *choose* between behaviours.

## Concept 14 — Selection using MUXes

<!-- Tree -->

How can one circuit produce different outputs?

```mermaid
flowchart LR
    A["input A"] --> MUX
    B["input B"] --> MUX
    SEL["select"] --> MUX
    MUX --> OUT["output"]
```

$$\text{out} = \text{select} \;?\; A : B$$

You built this in Autumn and again in the transition lab.

**MUXes allow selection between combinational paths — and therefore between behaviours.**

## Concept 15 — The ALU

The ALU is a functional block with selectable behaviour:

$$\text{OUT} = f(A,\, B,\, \text{control})$$

```mermaid
flowchart LR
    A["A"] --> ALU
    B["B"] --> ALU
    CTL["control"] --> ALU
    ALU --> OUT["OUT"]
```

- control = 00 → ADD
- control = 01 → SUB
- control = 10 → AND
- control = 11 → ...

**One block, many functions. The control input selects the function.**

## Concept 16 — Register file addressing

<!-- Tree -->

The register file is indexed storage.

Instruction fields are the addresses:

- `rs = 1` → read R1
- `rt = 2` → read R2
- `rd = 3` → write R3

```mermaid
flowchart LR
    RS["rs field"] --> RF["Register File"]
    RT["rt field"] --> RF
    RF --> A["data A"]
    RF --> B["data B"]
    RD["rd field"] --> RF
    WD["write data"] --> RF
```

The fields do not contain values — they select *which* values to use.

## Concept 17 — Instruction fields drive control

How do instruction bits control the datapath?

```
[ADD | 3 | 1 | 2]
```

```mermaid
flowchart LR
    OP["opcode: ADD"] --> ALU["ALU control"]
    RS["rs: 1"] --> RF1["RF read addr A"]
    RT["rt: 2"] --> RF2["RF read addr B"]
    RD["rd: 3"] --> RF3["RF write addr"]
```

**Fields are interpreted as control signals that configure the datapath.**

No computation yet — just wiring and selection.

## Concept 17 — What does configuring mean?

<!-- Tree -->

When we say the opcode *configures* the ALU:

- opcode = ADD → ALU select lines set for addition
- opcode = SUB → ALU select lines set for subtraction

The opcode bits connect — through decode logic — directly to the ALU control input.

There is no software doing this. It is wires and gates.

## Concept 18 — The datapath implements the instruction function

Putting it together:

```mermaid
flowchart LR
    RF["Register File"] --> A["A"]
    RF --> B["B"]
    A --> ALU["ALU"]
    B --> ALU
    OP["opcode"] --> ALU
    ALU --> RES["result"]
    RES --> RF
```

$$\text{state}' = f_{\text{instruction}}(\text{state})$$

- Registers supply state
- ALU computes the function
- Result writes back to the register file

**The datapath is the physical realisation of the instruction function.**

---

# Mid-slot break

---

## 💬 Mentimeter 1

<!-- Tree -->

**Question for discussion:**

> The instruction `[ADD | 3 | 1 | 2]` and `[SUB | 3 | 1 | 2]` use
> identical register fields. What is different in the hardware between
> executing one and the other? What is identical?

Think first — then we will discuss.

---

# Part 2b — Execution Over Time

## Where we are in Part 2b

<!-- Tree -->

We can execute *one* instruction.

The datapath computes the right function.  
The register file supplies and receives state.

Now: what happens when we execute many instructions in sequence?

## Concept 19 — Single-cycle state update

One instruction, one cycle:

```
R1 = 5,  R2 = 7
ADD R3, R1, R2
```

- Cycle begins: R1=5, R2=7 are the inputs
- ALU computes: 5 + 7 = 12
- Cycle ends: R3 captures 12

$$\text{state}_1 = f_{\text{ADD}}(\text{state}_0)$$

**One cycle = one state transformation.**

## Concept 20 — A program is a sequence

<!-- Tree -->

A program is a sequence of instructions.

Each instruction transforms state:

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

```
ADD R3, R1, R2     → state₁ = f_ADD(state₀)
SUB R4, R3, R1     → state₂ = f_SUB(state₁)
AND R5, R4, R2     → state₃ = f_AND(state₂)
```

The output of one instruction is the input to the next.

## Concept 21 — Where do instructions come from?

<!-- Tree -->

We have described instructions as if they simply arrive.

Something must:

- *store* the instruction sequence
- *select* the current instruction
- *advance* to the next one

This requires a component we have not yet introduced.

We will call it the **Program Counter** — and we will study it properly in Lecture 4.

For now: the PC is a register that holds the address of the current instruction, and increments each cycle.

## Concept 22 — Putting the system together

What components does a CPU require?

```mermaid
flowchart LR
    IM["Instruction Memory"] --> DEC["Decode"]
    DEC --> RF["Register File"]
    DEC --> ALU["ALU"]
    RF --> ALU
    ALU --> RF
    PC["Program Counter"] --> IM
    ALU -.->|"branch"| PC
```

- **Instruction memory** — stores the program
- **Register file** — stores current state
- **ALU** — computes the function
- **Program counter** — selects the next instruction

## Concept 22 — Harvard architecture

<!-- Tree -->

EEP1 keeps two memory spaces separate:

- **Instruction memory** — read only during execution, addressed by PC
- **Data memory** — read and written by load/store instructions

This is the **Harvard architecture**.

It simplifies the datapath: instruction fetch and data access never conflict.

Von Neumann machines use a single memory — more flexible, but more complex.

You will see both in this module.

## Concept 23 — The execution cycle

The CPU repeats the same sequence every cycle:

```mermaid
flowchart LR
    F["Fetch instruction\n(PC → instruction memory)"] --> D["Decode fields"]
    D --> EX["Execute\n(ALU + register file)"]
    EX --> UP["Update state\n(write result)"]
    UP --> F
```

**Fetch → Decode → Execute → Update → repeat.**

Each pass through this loop is one instruction, one cycle.

## Concept 23 — EEP1 is one cycle per instruction

<!-- Tree -->

EEP1 is designed so that every instruction completes in exactly one clock cycle.

This is a deliberate simplification:

- The datapath and control are easier to understand
- There is no overlap between instructions
- What you see in the lab is exactly one pass per cycle

Real processors overlap many instructions simultaneously — that is pipelining, which we will study later in the term.

For now, one cycle = one complete instruction.

## Concept 24 — Complete execution model

<!-- Tree -->

We now have a complete abstract model of computation:

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

where:

- state is the register file contents
- instr[n] is fetched from instruction memory
- f is implemented by the datapath
- n advances each cycle via the PC

This model describes *what* the machine does.  
The datapath and control describe *how* it does it.

## Concept 25 — The ISA revisited

<!-- Tree -->

The **Instruction Set Architecture** is the formal statement of this model:

- The set of valid instructions and their formats
- The effect of each instruction on state
- The rules for sequencing

The ISA is the *contract*:

- Programmers write to it
- Hardware implements it
- The two sides are decoupled

EEP1 has a small, clean ISA. We will use it as our working example throughout the term.

## Concept 26 — Above and below the ISA

<!-- Tree -->

The ISA sits at the centre of the system:

- **Above**: assembly language, compilers, operating systems
- **Below**: datapath, control logic, memory, timing

Everything above the ISA sees *instructions and state*.  
Everything below the ISA sees *gates, wires, and clock edges*.

We will return to this picture — and make it more precise — as the term develops.

## What we have established

<!-- Tree -->

- The datapath implements f(state) = state' in hardware
- MUXes and ALU control select behaviour from instruction fields
- One cycle = one instruction = one state transformation
- A program is a sequence of such transformations
- The PC sequences through instruction memory
- EEP1 is Harvard, one cycle per instruction
- The ISA is the contract between programmer and hardware

**Next: Lecture 3 — the datapath in detail.**

---

## 💬 Mentimeter 2

<!-- Tree -->

**Question for reflection:**

> We said the ISA decouples the programmer from the hardware.
>
> Could two completely different hardware implementations
> run the same program correctly?
> What would they need to agree on?

Think first — then we will discuss.
