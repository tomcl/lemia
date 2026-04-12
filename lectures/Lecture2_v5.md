---
title: DECA Part 2 - Computer Architecture
subtitle: From Fixed Function to Programmable Machine
author: Thomas Clarke
---

## Where we are

<!-- tree -->

Last week:

* An instruction is a structured bit pattern
* Fields select registers and operations
* $\text{state}' = f_\text{instr}(\text{state})$

In the transition lab:

* You are building circuits that compute by applying a function to stored values each cycle

This week: how do these connect?

## Your transition lab circuit

```mermaid
graph LR
    RQ["R (current state)"] --> F["Combinational logic: ×13"]
    F --> RD["R.D (next state)"]
    RD --> |"clock edge"| RQ
```
---

Every cycle: $R_{\textrm{next}} = f(R_{\textrm{current}})$

The function $f$ is wired in. The hardware *is* the computation.

## What if we want a different function?

<!-- tree -->

Your ×13 circuit computes one function, forever.

What if we wanted the same hardware to compute ×13 *or* ×7, depending on an input signal?

You already know how.

## A MUX selects which function runs

```mermaid
graph LR
    RQ["R"] --> M13["×13"]
    RQ --> M7["×7"]
    M13 --> MUX
    M7 --> MUX
    SEL["select"] --> MUX
    MUX --> RD["R.D"]
    RD --> |"clock"| RQ
```

---

select = 0 → multiply by 13

select = 1 → multiply by 7

Same registers, same clock, same structure. The control input chooses the behaviour.

## A CPU does exactly this

<!-- tree -->

A CPU datapath is a circuit like the one you built:

* Registers store the current state
* Combinational logic computes the next state
* A clock edge captures the result

The difference: the control input that selects the function **is the instruction**.

**The instruction word drives a bundle of control signals.**

## The ALU: selecting the operation

```mermaid
graph LR
    A["A (from register file)"] --> ALU
    B["B (from register file)"] --> ALU
    CTRL["control (from opcode)"] --> ALU
    ALU --> OUT["result"]
```
---

$$\text{OUT} = f(A, B, \text{control})$$

* control = 00 → ADD
* control = 01 → SUB
* control = 10 → AND

The opcode field selects the operation, just as the select line chose ×13 or ×7.

## How do we choose the codes?

<!-- tree -->

Why does 00 mean ADD and 01 mean SUB?

It is a design decision — just like state assignment in FSMs.

Two approaches:

* **Direct encoding:** opcode bits *are* the ALU control signals. Simple, but the encoding is constrained by the ALU design.
* **Decoded encoding:** opcode bits go through a decode block that generates control signals. More flexible, but requires extra logic.

EEP1 uses a decode block. We will see why in L3.

## The datapath: fields as control signals

<!-- colwidth=60 -->

```mermaid
graph LR
    INSTR["Instruction word"] --> |"opcode"| ALU_CTRL["ALU control"]
    INSTR --> |"ra"| RF_RA["RF read addr A"]
    INSTR --> |"rb"| RF_RB["RF read addr B"]
    INSTR --> |"rc"| RF_WR["RF write addr"]
    RF["Register File"] --> |"data A"| ALU["ALU"]
    RF --> |"data B"| ALU
    ALU_CTRL --> ALU
    ALU --> |"result"| RF
```

---

**Each field is a control signal. Each drives a different part of the datapath.**
@@0.5
* opcode → ALU control: selects the operation
* ra, rb → register file read addresses: select inputs
* rc → register file write address: selects destination
@@0.5
The ALU's **interface** is: A in, B in, control in, result out. That is all we need to use it.

## From bits to meaning

<!-- tree -->

In L1 we said: bits require interpretation.

Now we can be precise about two separate steps:

1. **Field boundaries** determine where the wires go — which bits connect to which part of the hardware
2. **Field interpretation** says what those bits control — the register file, the ALU, or the write address

The field boundaries are fixed by wiring. The interpretation depends on what sits at the other end of each wire.

## Five levels: tracing one instruction

We can now describe any instruction at five levels, from what the programmer writes down to what the hardware does:

| Level | Content |
|-------|---------|
| **Assembler** | `ADD R3, R1, R2` |
| **Encoding** | opcode = 00, rc = 011, ra = 001, rb = 010 |
| **Fields** | `[00 | 011 | 001 | 010]` — bit pattern in instruction memory |
| **Control signals** | ALU control: ADD, read port A: R1, read port B: R2, write addr: R3 |
| **State change** | R1=5, R2=7 → ALU computes 12 → R3 := 12 |

---

**Five levels of description. Same instruction. Each level answers a different question.**

## The same trace for SUB

Now consider `SUB R3, R1, R2` with the same register values.

| Level | ADD | SUB |
|-------|-----|-----|
| **Encoding** | opcode = 00 | opcode = 01 |
| **Fields** | `[00 | 011 | 001 | 010]` | `[01 | 011 | 001 | 010]` |
| **Control signals** | ALU control: ADD | ALU control: SUB |
| **State change** | R3 := 12 | R3 := −2 |

Only the opcode encoding changed → only the ALU control line changed → only the result changed.

Everything else — register reads, write address, data flow — identical.

## Part 2a summary

<!-- tree -->

* The transition lab pattern is the CPU pattern: registers → function → registers
* In a CPU, the instruction word selects which function runs
* Opcode encoding is a design decision, like state assignment in FSMs
* Field boundaries determine where wires go; field interpretation says what they control
* Five levels: assembler → encoding → fields → control signals → state change

# Mid-slot break

## Mentimeter 1

<!-- tree -->

`[ADD | 3 | 1 | 2]` and `[SUB | 3 | 1 | 2]` use identical register fields.

* In the hardware, what is different between executing one and the other?
* What is identical?

Think first — then we will discuss.

# Part 2b — Execution Over Time

## One instruction done. Now what?

<!-- tree -->

We can execute one instruction: one cycle, one state transformation.

Now: how does a sequence of instructions execute?

Two things are needed:

* somewhere to store the instructions
* something to select the next one

## Instruction memory

Instructions are stored in a separate memory.

Each location holds one instruction. Each location has an address.

For EEP1: instruction memory is read-only during execution. The program is loaded before the machine runs.

## The Program Counter

```mermaid
graph LR
    PC["PC (register)"] --> |"address"| IMEM["Instruction Memory"]
    IMEM --> |"instruction"| DATAPATH["Datapath"]
    PC --> ADD1["+1"]
    ADD1 --> |"next address"| PC
```

The Program Counter is a register that holds the address of the current instruction.

Each cycle it increments: $PC_\text{next} = PC + 1$

That is all it does — for now.

## Tracing a program: the setup

Initial state: R0 = 3, R1 = 5, R2 = 7, R3 = 0

Program (starting at address 0):

```text
0: ADD R3, R0, R1
1: SUB R1, R3, R2
2: ADD R2, R1, R0
```

We will trace this cycle by cycle, across all five levels.

## Cycle 1: ADD R3, R0, R1

| Level | Detail |
|---|---|
| **PC** | 0 |
| **Encoding** | opcode = 00, rc = 011, ra = 000, rb = 001 |
| **Fields** | `[00 | 011 | 000 | 001]` |
| **Control signals** | ALU: ADD, read R0 and R1, write R3 |
| **Computation** | 3 + 5 = 8 |
| **State after** | R0=3, R1=5, R2=7, **R3=8**, PC=1 |

## Cycle 2: SUB R1, R3, R2

| Level | Detail |
|---|---|
| **PC** | 1 |
| **Encoding** | opcode = 01, rc = 001, ra = 011, rb = 010 |
| **Fields** | `[01 | 001 | 011 | 010]` |
| **Control signals** | ALU: SUB, read R3 and R2, write R1 |
| **Computation** | 8 − 7 = 1 |
| **State after** | R0=3, **R1=1**, R2=7, R3=8, PC=2 |

Notice: R3 was written last cycle. This cycle, we read the new value.

The output of each instruction is available as input to the next.

## Cycle 3: ADD R2, R1, R0

| Level | Detail |
|---|---|
| **PC** | 2 |
| **Encoding** | opcode = 00, rc = 010, ra = 001, rb = 000 |
| **Fields** | `[00 | 010 | 001 | 000]` |
| **Control signals** | ALU: ADD, read R1 and R0, write R2 |
| **Computation** | 1 + 3 = 4 |
| **State after** | R0=3, R1=1, **R2=4**, R3=8, PC=3 |

## Why this works

Each instruction changed only one register. Everything else carried forward.

That is why the trace is manageable: we track what changes and carry forward what does not.

This is the locality property from L1 — and it is what makes sequential reasoning tractable. If every instruction rewrote all registers, this trace would be unmanageable.

<!-- table1col1=30 -->

---

|           | R0 | R1 | R2 | R3 |
|-----------|----|----|----|----|
| Initial   | 3  | 5  | 7  | 0  |
| Cycle 1   |    |    |    | 8  |
| Cycle 2   |    | 1  |    |    |
| Cycle 3   |    |    | 4  |    |

## What we did not need

<!-- tree -->

We traced three instructions through the machine using five levels.

At each cycle we used the ALU's interface — A in, B in, control in, result out — without knowing how it adds internally.

We used the register file's interface — addresses in, data out — without knowing how it selects between registers.

We used the instruction memory's interface — address in, instruction out — without knowing how it is built.

Working with interfaces is how you will approach the EEP1 design: 18 sheets, but you only need to look inside the ones relevant to your current question.

## Try it yourself

<!-- tree -->

A new instruction: `XOR R2, R0, R1`

You do not know how XOR is computed inside the ALU.

* Can you fill in the five-level trace?
* Which level can you not complete?

# Part 2c — The Instruction Set Architecture (ISA)

<!-- tree -->

## Five levels and a boundary

<!-- tree -->

Look at the five-level trace again.

The **ISA** is the contract at the boundary: given this encoding, these are the guaranteed effects on state.

---

| Level | Who cares? |
|-------|------------|
| **Assembler** | programmer |
| **Encoding** | programmer and hardware |
| **Fields** | hardware |
| **Control signals** | hardware |
| **State change** | programmer and hardware |



## Above and below the ISA

```mermaid
graph TB
    SW["Above the ISA: assembler, compilers, OS"] --> ISA["ISA: the contract"]
    ISA --> HW["Below the ISA: datapath, control, memory, timing"]
```

---

Everything above sees instructions and state.

Everything below sees gates, wires, and clock edges.

The programmer relies on the ISA. The hardware must preserve it.

## What the ISA specifies

* The set of instructions and their encodings
* The registers visible to the programmer
* The effect of each instruction on state
* The rule for sequencing: $PC_\text{next} = PC + 1$ (for now)

What the ISA does **not** specify: how the ALU works, how the register file is built, how fast the clock runs, how many gates are used.

Next week (L3): we go below the ISA and look inside the datapath.

## Part 2c summary

<!-- tree -->

* The five-level trace reveals a natural boundary
* The ISA sits at that boundary: encoding and state change are the contract
* Above the ISA: what the instruction means
* Below the ISA: how the hardware implements it
* Different hardware can implement the same ISA

## Mentimeter 2

<!-- tree -->

Two completely different hardware designs run the same program and produce the same final register values.

* What must they agree on?
* What are they free to do differently?

Think first — then we will discuss.
