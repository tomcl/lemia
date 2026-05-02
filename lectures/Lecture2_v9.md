---
title: DECA Part 2 - Computer Architecture
subtitle: From Fixed Function to Programmable Machine
author: Thomas Clarke
footer: DECA2 Lecture 2
---


## Where we are




Last week:

* An instruction is a structured bit pattern
* Fields select registers and operations
* $\text{state}' = f_\text{instr}(\text{state})$

In the transition lab:

* You are building circuits that compute by applying a function to stored values each cycle

This week: how do these connect?

## Your transition lab circuit

<!-- colwidth=40 textfontsize=20-->

```mermaid
graph TD
    RQ["R.Q (current state)"] --> F["Combinational logic: ×13"]
    F --> RD["R.D (next state)"]
    RD --> |"clock edge"| RQ
```
---

Every cycle: $R_{\text{next}} = f(R_{\text{current}})$

The function $f$ is wired in. The hardware *is* the computation.

This pattern — data moving between registers through combinational logic each clock cycle — is called the **Register Transfer Level (RTL)**.

At register transfer Level we define computation from:

- Combinational logic: computes $f$
- Registers (state) store $R$.

## What if we want a different function?

<!-- tree -->

Your ×13 circuit computes one function, forever.

What if we wanted the same hardware to compute ×13 *or* ×7, depending on an input signal?

You already know how.

## A MUX selects which function runs

```mermaid
graph LR
    RQ["R.Q"] --> M13["×13"]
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


```mermaid{fontSize=40}
graph LR
    A["A (from register file)"] --> ALU
    B["B (from register file)"] --> ALU
    CTRL["control (from opcode)"] --> ALU
    ALU --> OUT["result"]
```
---

$\text{OUT} = f(A, B, \text{control})$

* control = 00 → ADD
* control = 01 → SUB
* control = 10 → AND

The 2 bit opcode field in this example selects the operation, just as the select line chose ×13 or ×7.


## From opcode to control signals

<!-- textfontsize=20 -->

In L1 we saw that choosing which bit pattern means which operation is a design decision — like state assignment in FSMs.

But the opcode bits do not necessarily drive the ALU directly. Two approaches:

* **Direct encoding:** opcode bits *are* the ALU control signals. Simple, but the encoding is constrained by the ALU design.
* **Decoded encoding:** opcode bits go through a decode block that generates control signals. More flexible, but requires extra logic.

EEP1 uses a decode block. We will see why in L3.

**Decode is the step that maps instruction bits to control signals.**

## The datapath: fields as control signals

%% colwidth=50 lhsbig  


```mermaid
%%{init: {'themeVariables': { 'fontSize': '40px' }, 'flowchart': { 'nodeSpacing': 30, 'rankSpacing': 120 }}}%%
graph TB
    INSTR["Instruction word"] --> |"opcode"| ALU_CTRL["ALU control"]
    INSTR --> |"ra"| RF_RA["RF read addr A"]
    INSTR --> |"rb"| RF_RB["RF read addr B"]
    INSTR --> |"rc"| RF_WR["RF write addr"]
    RF_RA --> RF["Register File"]
    RF_RB --> RF
    RF_WR --> RF
    RF --> |"data A"| ALU["ALU"]
    RF --> |"data B"| ALU
    ALU_CTRL --> ALU
    ALU --> |"result"| RF
```

---

**Each field is a control signal. Each drives a different part of the datapath.**

The ALU's **interface** is: A in, B in, control in, result out. That is all we need to use it.

## From bits to meaning

%% colwidth=45 rhsbig

In L1 we said: bits require interpretation.

Now we can be precise about two separate steps:

1. **Field boundaries** — fixed by wiring
2. **Field interpretation** — depends on what sits at the other end of each bus

---

```mermaid
flowchart TB
    BITS["1011 0010 0011 0101"]
    BITS -->|"step 1: split<br/>(fixed by wiring)"| FIELDS["opcode | rc | rb | ra"]
    FIELDS -->|"step 2: interpret<br/>(determined by destination)"| ROLES["select op | write addr | read addrs"]
```

## Five levels: tracing one instruction

<!-- colwidth=40 table1col1=25 -->

We can now describe any instruction at five levels, from what the programmer writes down to what the hardware does:

**Five levels of description. Same instruction. Each level answers a different question.**

---

| Level | Content |
|-------|---------|
| **Assembler** | `ADD R3, R1, R2` |
| **Machine code** | `[00 | 011 | 001 | 010]` — bit pattern in instruction memory |
| **Decode** | opcode → ADD, rc → R3, ra → R1, rb → R2 |
| **Control signals** | ALU control: ADD, read port A: R1, read port B: R2, write addr: R3 |
| **State change** | R1=5, R2=7 → ALU computes 12 → R3 := 12 |


## The same trace for SUB

<!-- colwidth=40 table1col1=20 tablefontsize = 15-->

Now consider `SUB R3, R1, R2` with the same register values.

The machine code changed in only one field 

→ only the decode of that field changed 

→ only the result changed.

Everything else — register reads, write address, data flow — identical.

---

| Level | ADD | SUB |
|-------|-----|-----|
| **Machine code** | `[00|011|001|010]` | `[01|011|001|010]` |
| **Decode** | opcode → ADD | opcode → SUB |
| **Control signals** | ALU control: ADD | ALU control: SUB |
| **State change** | R3 := 12 | R3 := −2 |



## Part a summary

<!-- tree -->

* The transition lab pattern is the CPU pattern: registers → function → registers
* This is the Register Transfer Level (RTL)
* In a CPU, the instruction word selects which function runs
* Field boundaries determine where wires go; field interpretation says what they control
* Five levels: assembler → machine code → decode → control signals → state change

# Mid-slot break

## Mentimeter 1

<!-- tree -->

`[ADD | 3 | 1 | 2]` 

and 

`[SUB | 3 | 1 | 2]` 

use identical register fields.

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

## The Program Counter

<!-- colwidth=40  lhsbig -->

```mermaid
graph TB
    PC["PC (register)"] --> |"address"| IMEM["Instruction Memory"]
    IMEM --> |"instruction"| DATAPATH["Datapath"]
    PC --> ADD1["+1"]
    ADD1 --> |"next address"| PC
```

---

Recall from L1: instructions are stored in a separate instruction memory, each at its own address.

The Program Counter is a register that holds the address of the current instruction.

Each cycle it increments: 

@@1

$PC_\text{next} = PC + 1$

@@1

For now, it always increments. Without a way to change the PC, every program runs in fixed order. Branches and jumps, which we cover in L4, are what make programs flexible.

## The execution cycle

<!-- colwidth=50 lhsbig -->

```mermaid
flowchart TB
    PC["PC"] -->|"address"| IMEM["Instruction Memory"]
    IMEM -->|"instruction"| FIELDS["opcode | rc | rb | ra"]
    FIELDS -->|"opcode"| ALUC["ALU control"]
    FIELDS -->|"ra,rb"| RFR["RF read addrs"]
    FIELDS -->|"rc"| RFW["RF write addr"]
    RFR --> RF["Register File"]
    RFW --> RF
    RF -->|"data A,B"| ALU["ALU"]
    ALUC --> ALU
    ALU -->|"result"| RF
    PC -->|"+1"| PC
```


---

Every cycle, in one picture:

* PC selects the instruction in instruction memory
* the instruction's fields drive the datapath's control signals
* the ALU computes; the result writes back to the register file
* the PC advances

**This is the loop. Every instruction is one pass through it.**

## Tracing a program: the setup

Initial state: R0 = 3, R1 = 5, R2 = 7, R3 = 0

Program (starting at address 0):
@@0.5
```text
0: ADD R3, R0, R1
1: SUB R1, R3, R2
2: ADD R2, R1, R0
```
@@0.5
We will trace this cycle by cycle, across all five levels. Each cycle changes only one register: locality.

## Cycle 1: ADD R3, R0, R1

R3 was 0. This cycle, we write a new value to R3.

The next instruction will see the updated R3.



<!-- table1col1=27 colwidth=35 -->

---

| Level | Detail |
|---|---|
| **PC** | 0 |
| **Assembler** | ADD R3, R0, R1 |
| **Machine code** | `[00 | 011 | 000 | 001]` |
| **Decode** | opcode → ADD, rc → R3, ra → R0, rb → R1 |
| **Control signals** | ALU: ADD, read R0 and R1, write R3 |
| **Computation** | 3 + 5 = 8 |
| **State after** | R0=3, R1=5, R2=7, **R3=8**, PC=1 |

## Cycle 2: SUB R1, R3, R2

Notice: R3 was written last cycle. This cycle, we read the new value.

The output of each instruction is available as input to the next.

<!-- colwidth = 35 table1col1=25 -->



---

| Level | Detail |
|---|---|
| **PC** | 1 |
| **Assembler** | SUB R1, R3, R2 |
| **Machine code** | `[01 | 001 | 011 | 010]` |
| **Decode** | opcode → SUB, rc → R1, ra → R3, rb → R2 |
| **Control signals** | ALU: SUB, read R3 and R2, write R1 |
| **Computation** | 8 − 7 = 1 |
| **State after** | R0=3, **R1=1**, R2=7, R3=8, PC=2 |

## Cycle 3: ADD R2, R1, R0

<!-- table1col1=25 colwidth=35 -->

Finally...

---

| Level | Detail |
|---|---|
| **PC** | 2 |
| **Assembler** | ADD R2, R1, R0 |
| **Machine code** | `[00 | 010 | 001 | 000]` |
| **Decode** | opcode → ADD, rc → R2, ra → R1, rb → R0 |
| **Control signals** | ALU: ADD, read R1 and R0, write R2 |
| **Computation** | 1 + 3 = 4 |
| **State after** | R0=3, R1=1, **R2=4**, R3=8, PC=3 |

## Why this works

Each instruction changed only one register. Everything else carried forward — we track what changes and carry forward what does not.

This is the locality property from L1, and it is what makes sequential reasoning tractable.

<!-- table1col1=25 colwidth=60 -->

---

|           | R0 | R1 | R2 | R3 |
|-----------|----|----|----|----|
| Initial   | 3  | 5  | 7  | 0  |
| Cycle 1   |    |    |    | 8  |
| Cycle 2   |    | 1  |    |    |
| Cycle 3   |    |    | 4  |    |

## Interfaces

<!-- tree -->

Tracing these instructions does not require knowledge of the internals of the hardware. We used **interfaces** to simplify our model.

## What we did not need

<!-- textfontsize=20 -->


We traced three instructions through the machine using five levels.

- We used the ALU's interface without knowing how it computes internally.

- We used the register file's interface — addresses in, data out — without knowing how it selects between registers.

- We used the instruction memory's interface — address in, instruction out — without knowing how it is built.

Working with interfaces is how you will approach the EEP1 design: 18 sheets, but you only need to look inside the ones relevant to your current question.

## Try it yourself

<!-- tree -->

A new instruction: `XOR R2, R0, R1`

You do not know how XOR is computed inside the ALU.

* Can you fill in the five-level trace?
* Which level can you not complete?

# Part 2c — The Instruction Set Architecture (ISA)

## Let's be more precise

<!-- tree -->

Remember: $f_\text{instr}(\text{state})$?

We now replace $\text{instr}$ by $\iota$ which represents an arbitrary instruction so that: 

- $\text{enc}_\iota$ is the binary machine code encoding of $\iota$
- $f_\iota$ defines the effect of instruction $\iota$ on state: $\text{state}'=f_\iota(\text{state})$


## Five levels revisited


Look at the five-level trace again.

<!-- colwidth=30 table1col1=25 tablefontsize=16 -->

---

| Level | Comments |
|-------|--------|
| **Assembler** | human-readable form of $\iota$ — designed to suggest what $f_\iota$ does |
| **Machine code** | **ISA specification:** encoding map: $\text{enc}_\iota$ |
| **Decode** | hardware implementation |
| **Control signals** | hardware implementation |
| **State change** | determined by $f_\iota$, produced by hardware |

## Defining the ISA

The **ISA** is a specification. It defines for all instructions $\iota$:

* an encoding map: $\iota \leftrightarrow \text{enc}_\iota$
* a semantic map: $\iota \rightarrow f_\iota$

Assembler notation is designed so that the mnemonic and operands tell you what $f_\iota$ does. The hardware must produce the state change that $f_\iota$ requires. How it gets there — levels 3 and 4 — is implementation.

## Above and below the ISA

<!-- colwidth=50 -->

```mermaid
graph TB
    SW["Above the ISA: assembler, compilers, OS"] --> ISA["ISA: the contract"]
    ISA --> HW["Below the ISA: datapath, control, memory, timing"]
```

---

The ISA also specifies (implicitly) what the state is: the programmer-visible registers and PC.

The programmer relies on the ISA as a specification. The hardware must correctly implement it.

## What the ISA specifies

* The encoding map: $\iota \leftrightarrow \text{enc}_\iota$ between instructions and bit patterns
* The semantic map: $\iota \rightarrow f_\iota$
* The programmer-visible state: registers, PC, *(more in L3)*

$f_\iota$ updates the **whole** state — registers *and* PC. For now, every $f_\iota$ updates PC by the same simple rule: $PC_\text{next} = PC + 1$. In L4, branches and jumps will let $f_\iota$ choose where the PC goes — a richer semantics, but still part of $f_\iota$.

What the ISA does **not** specify: how the ALU works, how the register file is built, how fast the clock runs, how many gates are used.

Next week (L3): we go below the ISA and look inside the datapath.

## Part 2c summary

<!-- tree -->

* The five-level trace reveals a natural boundary
* The ISA specifies encoding $\text{enc}_\iota$ and semantics $f_\iota$ — these are **the contract**
* The hardware must produce the state change that $f_\iota$ requires
* How it does so (decode, control signals) is implementation
* Different hardware can implement the same ISA


## Mentimeter 2

<!-- tree -->

Two completely different hardware designs run the same program and produce the same final register values.

* What must they agree on?
* What are they free to do differently?

Think first — then we will discuss.
