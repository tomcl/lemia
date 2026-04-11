# L2 Specification — From Fixed Function to Programmable Machine

## Global constraints

- **Target teaching time:** ~90 minutes (two halves, break in between)
- **Total slides:** ~24–26
- **Slide style goal:** one idea per slide, low density
- **Prerequisites assumed:** L1 complete, transition lab in progress (Parts 1–4 done; Part 5 may be in progress)
- **Strict boundary:** No ALU internals, no FlagC, no immediate operands, no instruction format details beyond opcode/rc/ra/rb. Those belong to L3.
- **PC policy:** Introduced as a component with a clear interface. No branching, no control path. Just enough to explain sequential execution.

---

## Part 2a — From Fixed Function to Programmable Datapath

**Purpose:** Fuse the transition lab experience with the L1 instruction model. Establish that instruction fields are control signals configuring a general-purpose datapath.

---

### Slide 1 — Title

**DECA Spring — Lecture 2**
*From Fixed Function to Programmable Machine*

Thomas Clarke

---

### Slide 2 — Where we are

*Half-slide image: woodland/landscape (consistent with series)*

**Text:**

Last week:

- An instruction is a structured bit pattern
- Fields select registers and operations
- state' = f_instr(state)

In the transition lab:

- You built circuits that compute by applying a function to stored values each cycle

This week: how are these the same thing?

**Notes for delivery:** Brief — this is orientation, not recap. Students should recognise both threads. The question at the end is the lecture's driving question.

---

### Slide 3 — Your transition lab circuit

**Diagram (full slide):**

```mermaid
graph LR
    RQ["R (current state)"] --> F["Combinational logic: ×13"]
    F --> RD["R.D (next state)"]
    RD --> |"clock edge"| RQ
```

**Text beneath diagram:**

Every cycle: R_next = f(R_current)

The function f is wired in. The hardware *is* the computation.

**Notes:** This is their concrete experience. Name it, draw it, move on. Don't re-explain the lab.

---

### Slide 4 — What if we want a different function?

**Text:**

Your ×13 circuit computes one function, forever.

What if we wanted the same hardware to compute ×13 *or* ×7, depending on an input signal?

You already know how.

**Notes:** Pause here. Let students think. Most will get to "MUX" quickly.

---

### Slide 5 — A MUX selects which function runs

**Diagram:**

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

**Text:**

select = 0 → multiply by 13

select = 1 → multiply by 7

Same registers, same clock, same structure. The control input chooses the behaviour.

**Notes:** This is Concept 14 from the original draft, but grounded in the transition lab rather than presented abstractly.

---

### Slide 6 — A CPU does exactly this

**Text:**

A CPU datapath is a circuit like the one you built:

- Registers store the current state
- Combinational logic computes the next state
- A clock edge captures the result

The difference: the control input that selects the function **is the instruction**.

**Key statement (bold):**
**The instruction word is a bundle of control signals.**

**Notes:** This is the conceptual fusion point — the single most important idea in L2. Deliver it clearly, then let it breathe.

---

### Slide 7 — One datapath, many instructions

**Text:**

Three instructions, one machine:

    ADD R3, R1, R2    →  R3 := R1 + R2
    SUB R3, R1, R2    →  R3 := R1 − R2
    AND R3, R1, R2    →  R3 := R1 AND R2

Same registers read. Same register written. Different operation.

What changed? Only the opcode — one field of the instruction.

**Notes:** Concrete examples, minimal notation. Students can see that the opcode functions like the select line from slide 5.

---

### Slide 8 — The ALU: one block, many operations

**Diagram:**

```mermaid
graph LR
    A["A (from register file)"] --> ALU
    B["B (from register file)"] --> ALU
    CTRL["control (from opcode)"] --> ALU
    ALU --> OUT["result"]
```

**Text:**

OUT = f(A, B, control)

- control = 00 → ADD
- control = 01 → SUB
- control = 10 → AND

The ALU is the MUX-selected function block at the heart of the datapath.

**Notes:** Present the ALU as a black box with a defined interface. Do not go inside it — that's L3. The point is that the opcode drives the control input.

---

### Slide 9 — Fields drive the rest of the machine

**Text:**

    [ADD | 3 | 1 | 2]

- opcode → ALU control: selects ADD
- ra (= 1) → register file read port A: reads R1
- rb (= 2) → register file read port B: reads R2
- rc (= 3) → register file write address: writes R3

**Key statement:**
**Each field is a control signal. Each drives a different part of the datapath.**

**Notes:** This is not new relative to L1, but it's now motivated differently — fields are control signals *in the same sense* as the MUX select line in slide 5. Students who grasped the transition lab connection will find this natural.

---

### Slide 10 — The datapath

**Diagram (central to the lecture — make this clear and careful):**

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

**Text:**

The datapath implements:  state' = f_instr(state)

- Register file supplies state (via ra, rb)
- ALU computes the function (selected by opcode)
- Result writes back (to rc)

**Notes:** This is the complete picture for register-register ALU instructions. It's schematic, not the actual EEP1 layout — that comes in L3. But it's accurate as a model.

---

### Slide 11 — Tracing one instruction: assembler to state change

**Full-width table or diagram. Four rows, one per level:**

| Level | Content |
|-------|---------|
| **Assembler** | `ADD R3, R1, R2` |
| **Machine word** | `[ADD \| 3 \| 1 \| 2]` — bits split into fields |
| **Control signals** | opcode → ALU:ADD, ra → read R1, rb → read R2, rc → write R3 |
| **State change** | R1=5, R2=7 → ALU computes 12 → R3 := 12 |

**Key statement:**
**Four levels of description. Same instruction. Each level answers a different question.**

**Notes:** This is the core deliverable of Part 2a. Students should be able to reproduce this trace for any register-register ALU instruction. Spend time here. Walk through each row and the transitions between them.

---

### Slide 12 — Tracing again: SUB

**Same four-row table:**

| Level | Content |
|-------|---------|
| **Assembler** | `SUB R3, R1, R2` |
| **Machine word** | `[SUB \| 3 \| 1 \| 2]` |
| **Control signals** | opcode → ALU:SUB, ra → read R1, rb → read R2, rc → write R3 |
| **State change** | R1=5, R2=7 → ALU computes −2 → R3 := −2 |

**Text:**

Compare with slide 11. What changed?

Only the opcode → only the ALU control line → only the operation.

Everything else — register reads, write address, data flow — identical.

**Notes:** This sets up Mentimeter 1. Students see the comparison concretely before being asked to articulate it.

---

### Slide 13 — Part 2a summary

*Half-slide image*

**Text:**

- The transition lab pattern is the CPU pattern: registers → function → registers
- In a CPU, the instruction word selects which function runs
- Each instruction field is a control signal driving a different part of the datapath
- The datapath implements state' = f_instr(state)

---

### Slide 14 — Mid-slot break

*Full-slide image*

---

### Slide 15 — Mentimeter 1

**Text:**

`[ADD | 3 | 1 | 2]` and `[SUB | 3 | 1 | 2]` use identical register fields.

- In the hardware, what is different between executing one and the other?
- What is identical?

Think first — then we will discuss.

**Notes:** Students should be able to answer this precisely after the two traces. The answer is: only the ALU control lines differ; the register file addressing, the data flow paths, and the write-back are all the same. This reinforces the idea that the opcode selects behaviour while the other fields select data.

---

## Part 2b — Execution Over Time

**Purpose:** Extend from one instruction to a sequence. Introduce the PC as a minimal mechanism. Trace a short program across all four levels, cycle by cycle. Demonstrate reasoning about a partially-revealed system.

---

### Slide 16 — One instruction done. Now what?

*Half-slide image*

**Text:**

We can execute one instruction: one cycle, one state transformation.

Now: how does a sequence of instructions execute?

Two things are needed:

- somewhere to store the instructions
- something to select the next one

---

### Slide 17 — Instruction memory

**Text:**

Instructions are stored in a separate memory.

Each location holds one instruction. Each location has an address.

For EEP1: instruction memory is read-only during execution. The program is loaded before the machine runs.

**Notes:** Keep this minimal. Don't explain how memory works internally. The interface is: address in → instruction out. That's enough.

---

### Slide 18 — The Program Counter

**Diagram:**

```mermaid
graph LR
    PC["PC (register)"] --> |"address"| IMEM["Instruction Memory"]
    IMEM --> |"instruction"| DATAPATH["Datapath"]
    PC --> ADD1["+1"]
    ADD1 --> |"next address"| PC
```

**Text:**

The Program Counter is a register that holds the address of the current instruction.

Each cycle it increments: PC_next = PC + 1

That is all it does — for now.

**Notes:** "For now" signals that branching exists but is deferred. The PC is presented as a component with a clear interface: it produces an address, it increments. Students do not need to know more for the first lab.

---

### Slide 19 — The execution cycle

**Diagram (circular/sequential):**

```mermaid
graph LR
    F["Fetch: PC → instruction memory → instruction"] --> D["Decode: split instruction into fields"]
    D --> E["Execute: fields configure datapath, ALU computes"]
    E --> U["Update: result → register file, PC → PC+1"]
    U --> F
```

**Text:**

Every cycle, the same sequence:

**Fetch → Decode → Execute → Update → repeat**

One pass = one instruction = one cycle.

**Notes:** In EEP1, this all happens in a single clock cycle (combinational path from PC through instruction memory through decode through ALU to register write, all settling before the clock edge). Don't over-explain the timing — just establish the logical sequence.

---

### Slide 20 — Tracing a program: the setup

**Text:**

Initial state: R0 = 3, R1 = 5, R2 = 4, R3 = 0

Program (starting at address 0):

    0: ADD R3, R0, R1
    1: SUB R1, R2, R3
    2: ADD R2, R1, R0

We will trace this cycle by cycle, across all four levels.

**Notes:** This is the same program from L1 slide 24, but now we trace it through the hardware, not just the register state. Using the same program is deliberate — students recognise the register trace from L1 and can focus on the new dimension (hardware).

---

### Slide 21 — Cycle 1: ADD R3, R0, R1

**Full-width table:**

| | Detail |
|---|---|
| **PC** | 0 |
| **Fetched instruction** | `[ADD \| 3 \| 0 \| 1]` |
| **Control signals** | ALU: ADD, read R0 and R1, write R3 |
| **Computation** | 3 + 5 = 8 |
| **State after** | R0=3, R1=5, R2=4, **R3=8**, PC=1 |

**Notes:** Walk through slowly. Point to each level. "The PC is 0, so we fetch the instruction at address 0. The instruction splits into fields. The fields configure the datapath. The ALU adds. The result writes back. The PC increments."

---

### Slide 22 — Cycle 2: SUB R1, R2, R3

**Full-width table:**

| | Detail |
|---|---|
| **PC** | 1 |
| **Fetched instruction** | `[SUB \| 1 \| 2 \| 3]` |
| **Control signals** | ALU: SUB, read R2 and R3, write R1 |
| **Computation** | 4 − 8 = −4 |
| **State after** | R0=3, **R1=−4**, R2=4, R3=8, PC=2 |

**Text:**

Notice: R3 was written last cycle. This cycle, we read the new value.

The output of each instruction is available as input to the next.

**Notes:** This is the key observation about sequential composition — the state produced by one instruction is consumed by the next. Make it explicit.

---

### Slide 23 — Cycle 3: ADD R2, R1, R0

**Full-width table:**

| | Detail |
|---|---|
| **PC** | 2 |
| **Fetched instruction** | `[ADD \| 2 \| 1 \| 0]` |
| **Control signals** | ALU: ADD, read R1 and R0, write R2 |
| **Computation** | −4 + 3 = −1 |
| **State after** | R0=3, R1=−4, **R2=−1**, R3=8, PC=3 |

**Notes:** By now the pattern is clear. Students can see the machine operating as a system across time.

---

### Slide 24 — What we just did

*Half-slide image*

**Text:**

We traced three instructions through the machine. At each cycle we knew:

- which instruction was fetched (from the PC)
- how its fields configured the datapath
- what the ALU computed
- how the state changed

We did **not** need to know:

- how the ALU performs addition internally
- how instruction memory is built
- how the register file selects between registers

We used their interfaces.

**Notes:** This is the moment to let the partial-visibility observation land. Don't call it a method. Don't say "this is how you should reason." Just note what happened: we made progress with incomplete knowledge, by relying on interfaces. Students who are anxious about the 18-sheet lab should find this reassuring.

---

### Slide 25 — The ISA is the contract

*Half-slide image*

**Text:**

What we traced is completely described by:

- the set of instructions and their formats
- the effect of each instruction on state
- the rule that PC increments each cycle

This is the **Instruction Set Architecture** — the ISA.

The programmer writes to it. The hardware implements it. Neither needs to know the other's details.

**Notes:** This revisits the ISA concept from L1 but now it's grounded in the trace they just watched. It's no longer abstract — they've seen the contract operating.

---

### Slide 26 — Above and below the ISA

**Diagram:**

```mermaid
graph TB
    SW["Above the ISA: assembler, compilers, OS"] --> ISA["ISA: the contract"]
    ISA --> HW["Below the ISA: datapath, control, memory, timing"]
```

**Text:**

Everything above the ISA sees instructions and state.

Everything below the ISA sees gates, wires, and clock edges.

Next week (L3): we go below the ISA and look inside the datapath.

**Notes:** Clean handoff to L3. Sets expectations.

---

### Slide 27 — Part 2b summary

**Text:**

- The PC sequences through instruction memory: PC_next = PC + 1
- Each cycle: Fetch → Decode → Execute → Update
- One cycle = one instruction = one state transformation
- A program is a sequence of transformations: state_{n+1} = f_{instr[n]}(state_n)
- You can trace execution across levels using component interfaces, without knowing every internal detail

---

### Slide 28 — Mentimeter 2

*Half-slide image*

**Text:**

Two completely different hardware designs run the same program and produce the same final register values.

- What must they agree on?
- What are they free to do differently?

Think first — then we will discuss.

**Notes:** The answer: they must agree on the ISA — the instructions, their formats, and their effects on state. They are free to differ in everything below: gate-level implementation, timing, internal structure, number of pipeline stages, physical technology. This makes the ISA-as-contract idea concrete and consequential.

---

## Timing estimate

| Section | Slides | Minutes |
|---------|--------|---------|
| Orientation (slide 2) | 1 | 2 |
| From lab to CPU (slides 3–6) | 4 | 12 |
| One machine, many instructions (slides 7–10) | 4 | 12 |
| Four-level trace (slides 11–12) | 2 | 8 |
| Part 2a summary | 1 | 2 |
| Break | 1 | 10 |
| Mentimeter 1 + discussion | 1 | 10 |
| Execution over time (slides 16–19) | 4 | 10 |
| Program trace (slides 20–23) | 4 | 12 |
| Reflection + ISA (slides 24–26) | 3 | 8 |
| Part 2b summary | 1 | 2 |
| Mentimeter 2 + discussion | 1 | 10 |
| **Total** | **~28** | **~98** |

## Key conceptual threads

1. The transition lab circuit and the CPU datapath follow the same pattern
2. The instruction word is a bundle of control signals
3. Each field drives a different part of the datapath
4. Execution can be traced across four levels: assembler → machine word → control signals → state change
5. Sequential composition: output of one instruction is input to the next
6. You can reason about the system using interfaces, without knowing every component's internals
7. The ISA is the contract that separates what from how

## What this lecture does NOT cover (deferred to L3)

- ALU internals (how ADD/SUB are implemented)
- FlagC / carry / overflow
- Immediate operands
- Instruction format details (bit widths, encoding specifics)
- Shift operations as ALU functions
- Any EEP1-specific design sheets

## What this lecture does NOT cover (deferred to L4)

- Branching / conditional execution
- Flags (NZCV) as control signals
- Non-sequential PC updates
- The control path
