---
title: "DECA Spring — Lecture 2"
subtitle: "From Instruction Fields to Execution Over Time"
author: "Thomas Clarke"
---

# Part 2a — From Instruction Fields to Behaviour


## Where we are

<!-- Tree -->

Last week:

- An instruction is a structured bit pattern
- Fields address the register file and select behaviour
- An instruction is a state transformation: $\text{state}' = f_{\text{instr}}(\text{state})$

This week: how does hardware *implement* that function?

## You have just built this

<!-- Tree -->

In the transition lab:

- combinational logic computes a function of stored values
- a register captures the result each cycle

That is the CPU pattern.

The difference: in a CPU the *instruction fields* determine which function runs.

## Concept 13 — One machine, many instructions

Do we need different hardware for each instruction?

```
R3 := R1 + R2
R3 := R1 - R2
R3 := R1
```

Three operations — one machine.

**A single datapath implements many operations.**

The hardware must *choose* between behaviours each cycle.

## Concept 14 — Selection using MUXes

<!-- Tree -->

How can one circuit produce different outputs?

$$\text{out} = \text{select} \;?\; A : B$$

**MUXes select between combinational paths — and therefore between behaviours.**

---

```mermaid
flowchart LR
    A["A"] --> MUX
    B["B"] --> MUX
    SEL["select"] --> MUX
    MUX --> OUT["out"]
```



## Concept 15 — The ALU

<!-- colwidth=60 -->

The ALU is a functional block with selectable behaviour:

$$\text{OUT} = f(A,\; B,\; \text{control})$$


- control = 00 → ADD
- control = 01 → SUB
- control = 10 → AND

**One block, many functions.**

---


```mermaid
flowchart LR
    A --> ALU
    B --> ALU
    CTL["control"] --> ALU
    ALU --> OUT
```

## Concept 16 — Register file addressing



Instruction fields are addresses into the register file:

- `rs = 1` → read R1
- `rt = 2` → read R2
- `rd = 3` → write R3

The fields do not contain values.

**They select which values to use.**

## Not all fields are addresses (preview lecture 3)



So far:

- `ra`, `rb`, `rc` select **registers**
- fields act as **addresses into the register file**

But some instructions include **data directly**:

`ADD R2, R1, #5`

- `R1` → register value
- `5` → **value stored in the instruction**

**Not all instruction fields are addresses — some are data.**

We will see how this works in Lecture 3.




## Concept 17 — Fields drive control

```
[ADD | 3 | 1 | 2]
```

```mermaid
flowchart LR
    OP["opcode"] --> ALUC["ALU control"]
    RS["rs"] --> RFA["RF read addr A"]
    RT["rt"] --> RFB["RF read addr B"]
    RD["rd"] --> RFW["RF write addr"]
```

**Fields are control signals that configure the datapath.**

No computation yet — selection only.

## What does configuring mean?

<!-- Tree -->

opcode = ADD → ALU select lines set for addition

opcode = SUB → ALU select lines set for subtraction

The opcode bits connect through decode logic to the ALU control input.

No software. Wires and gates.

## Concept 18 — Datapath implements the function


$$\text{state}' = f_{\text{instruction}}(\text{state})$$

- Registers supply state
- ALU computes the function
- Result writes back

---


```mermaid
flowchart LR
    RF["Register File"] --> ALU
    OP["opcode"] --> ALU
    ALU --> RES["result"]
    RES --> RF
```

## Part 2a — summary

<!-- Tree -->

- MUXes select between behaviours
- The ALU is a function controlled by the opcode
- Register file fields are addresses, not values
- The datapath is the physical realisation of f(state) = state'



# Mid-slot break

---

## Mentimeter 1

<!-- Tree -->

**`[ADD | 3 | 1 | 2]` and `[SUB | 3 | 1 | 2]` use identical register fields.**

In the hardware — what is different between executing one and the other?

What is identical?

Think first — then we will discuss.


# Part 2b — Execution Over Time

## Part 2b — where we are

<!-- Tree -->

We can execute one instruction.

The datapath computes the right function.

Now: what happens when we execute many instructions in sequence?

## Concept 19 — Single-cycle state update

One instruction, one cycle:

```
R1=5, R2=7
ADD R3, R1, R2  →  R3=12
```

$$\text{state}_1 = f_{\text{ADD}}(\text{state}_0)$$

**One cycle = one state transformation.**

## Concept 20 — A program is a sequence

<!-- Tree -->

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

```
ADD R3, R1, R2   →  state₁
SUB R4, R3, R1   →  state₂
AND R5, R4, R2   →  state₃
```

The output of each instruction is the input to the next.

## Concept 21 — The Program Counter

<!-- Tree -->

Something must:

- store the instruction sequence
- select the current instruction
- advance to the next

The **Program Counter** is a register holding the address of the current instruction.

It increments each cycle.

Lecture 4 covers the PC in full.

## Concept 22 — Putting it together


- Instruction memory stores the program
- PC selects the current instruction
- Datapath executes it

---


```mermaid
flowchart LR
    PC["Program Counter"] --> IM["Instruction Memory"]
    IM --> DEC["Decode"]
    DEC --> RF["Register File"]
    DEC --> ALU
    RF --> ALU
    ALU --> RF
```

## Harvard architecture

<!-- Tree -->

EEP1 has two separate memory spaces:

- **Instruction memory** — addressed by PC, read only
- **Data memory** — read and written by load/store

This is the **Harvard architecture**.

Instruction fetch and data access never conflict.

Von Neumann uses one memory — more flexible, more complex.

## Concept 23 — The execution cycle

Every cycle, the same sequence:


**Fetch → Decode → Execute → Update → repeat.**

One pass = one instruction = one cycle.

---


```mermaid
flowchart LR
    F["Fetch"] --> D["Decode"]
    D --> EX["Execute"]
    EX --> UP["Update state"]
    UP --> F
```

## EEP1 is one cycle per instruction

<!-- Tree -->

Every EEP1 instruction completes in exactly one clock cycle.

This is a deliberate simplification:

- One pass through the datapath per instruction
- No overlap between instructions

Real processors pipeline many instructions simultaneously.

We study pipelining later in the term.

## Concept 24 — Complete execution model

<!-- Tree -->

$$\text{state}_{n+1} = f_{\text{instr}[n]}(\text{state}_n)$$

- state = register file contents
- instr[n] fetched from instruction memory by PC
- f implemented by the datapath
- n advances each cycle

This describes *what* the machine does.

Datapath and control describe *how*.

## Concept 25 — The ISA

<!-- Tree -->

The **ISA** is the formal statement of this model:

- Valid instructions and their formats
- Effect of each instruction on state
- Rules for sequencing

The ISA is the contract:

- Programmers write to it
- Hardware implements it

## Above and below the ISA

<!-- Tree -->

The ISA sits at the centre:

- **Above** — assembly, compilers, operating systems
- **Below** — datapath, control, memory, timing

Everything above sees instructions and state.

Everything below sees gates, wires, and clock edges.

We will make this picture precise as the term develops.

## Part 2b — summary

<!-- Tree -->

- One cycle = one instruction = one state transformation
- The PC sequences through instruction memory
- EEP1 is Harvard, one cycle per instruction
- The ISA is the contract between programmer and hardware

---

## Mentimeter 2

<!-- Tree -->

**Two completely different hardware designs run the same program correctly.**

- What must they agree on?
- What are they free to do differently?

Think first — then we will discuss.
