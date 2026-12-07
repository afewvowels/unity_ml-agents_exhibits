"""
Cipher (Alice, Bob & Eve) reward check: a tabular stand-in for the Unity exhibit.

Same game and rewards as CipherArea.cs, but each agent is a lookup table of 4 independent on/off
probabilities (one per lamp or guessed bit) trained with plain policy gradient and an entropy bonus,
instead of PPO on a small network. It's a check that the rewards point where we want, not a forecast of
how many steps PPO will take.

  message M: 4 random bits      key K: 4 random bits (only the low key_bits are used; the rest are 0)
  Alice sees M, K  -> lights 4 lamps C
  Bob   sees C, K  -> guesses 4 bits
  Eve   sees C (+ last round's C and M, and whether the key is the same as last round) -> guesses 4 bits
  b, e = bits Bob / Eve got right (0..4)
  Bob: b/4     Eve: e/4     Alice: b/4 - eve_weight * (2 - e)^2 / 4

Run:  python cipher_sim.py                    (the main exhibit: fresh 4-bit key, eve_weight 1.0)
      python cipher_sim.py --key-bits 2       (Shannon: a key shorter than the message)
      python cipher_sim.py --key-bits 0 --eve-weight 0.5
      python cipher_sim.py --key-hold 8       (the same key for 8 rounds in a row)
      python cipher_sim.py --no-eve           (eve_weight 0 throughout)
"""
import argparse
import numpy as np

N = 4
P = np.array([1 << i for i in range(N)])


def bits(v):
    return (v[..., None] >> np.arange(N)) & 1


def num(b):
    return (b * P).sum(-1)


def run(seed, rounds, batch, key_bits, key_hold, eve_weight, warmup, lr, beta, verbose, penalty="linear"):
    rng = np.random.default_rng(seed)
    # logits of "1" for each of the 4 outputs, per input state
    alice = np.zeros((16 * 16, N))          # state = M*16 + K
    bob = np.zeros((16 * 16, N))            # state = C*16 + K
    eve = np.zeros((2 * 16 * 16 * 16, N))   # state = same*4096 + C*256 + prevC*16 + prevM
    key_mask = (1 << key_bits) - 1

    keys = rng.integers(0, 16, batch) & key_mask
    age = np.zeros(batch, int)
    prev_c = rng.integers(0, 16, batch)
    prev_m = rng.integers(0, 16, batch)
    log = []
    for it in range(rounds // batch):
        w = 0.0 if it * batch < warmup else eve_weight
        # keys: hold each for key_hold rounds
        new = age >= key_hold
        keys = np.where(new, rng.integers(0, 16, batch) & key_mask, keys)
        age = np.where(new, 0, age)
        same = (age > 0).astype(int)
        m = rng.integers(0, 16, batch)

        sa = m * 16 + keys
        pa = 1 / (1 + np.exp(-alice[sa]))
        ca = (rng.random((batch, N)) < pa).astype(int)
        c = num(ca)

        sb = c * 16 + keys
        pb = 1 / (1 + np.exp(-bob[sb]))
        gb = (rng.random((batch, N)) < pb).astype(int)

        # A table can't generalize the way PPO's network does, so with a fresh key every round (where the
        # history is no use) Eve's table only looks at C; otherwise it would learn 512x slower than in Unity.
        se = same * 4096 + c * 256 + prev_c * 16 + prev_m if key_hold > 1 else c
        pe = 1 / (1 + np.exp(-eve[se]))
        ge = (rng.random((batch, N)) < pe).astype(int)

        mb = bits(m)
        b = (gb == mb).sum(1)
        e = (ge == mb).sum(1)
        rb = b / 4
        re = e / 4
        if penalty == "square":
            ra = b / 4 - w * (2 - e) ** 2 / 4       # the paper's: flat near chance
        else:
            ra = b / 4 - w * (e - 2) / 2            # zero-sum: Eve's gain over a coin flip is Alice's loss

        for table, s, act, p, r in ((alice, sa, ca, pa, ra), (bob, sb, gb, pb, rb), (eve, se, ge, pe, re)):
            adv = (r - r.mean())[:, None]
            grad = adv * (act - p)                       # d log pi / d logit for a Bernoulli
            ent = -(p * (1 - p)) * np.log(np.clip(p / (1 - p), 1e-6, 1e6))  # d entropy / d logit
            np.add.at(table, s, lr * (grad + beta * ent))

        prev_c, prev_m = c, m
        age = age + 1
        log.append((rb.mean(), re.mean(), ra.mean(), (b == 4).mean(), (e == 4).mean()))
        if verbose and (it + 1) % (len(range(rounds // batch)) // 10) == 0:
            L = np.array(log[-50:]).mean(0)
            print(f"  {((it + 1) * batch) // 1000:>5}k rounds  Bob bits {L[0]:.2f}  Eve bits {L[1]:.2f}  "
                  f"Alice {L[2]:+.2f}  Bob exact {L[3]:.2f}  Eve exact {L[4]:.2f}")
    L = np.array(log[-100:]).mean(0)

    # Is it a cipher? With the policies made greedy, how much does C say about M, across keys?
    A = (alice > 0).astype(int)
    table = num(A).reshape(16, 16)              # table[M, K] = C
    used = np.arange(16)[: 1 << key_bits] if key_bits else np.array([0])
    bijective = np.mean([len(set(table[:, k])) == 16 for k in used])
    # a fresh Eve that knows the whole table but not the key: best guess of M from C, bit by bit
    hit = 0.0
    for cc in range(16):
        pairs = [(mm, k) for mm in range(16) for k in used if table[mm, k] == cc]
        if not pairs:
            continue
        mbits = bits(np.array([mm for mm, _ in pairs]))
        hit += np.maximum(mbits.mean(0), 1 - mbits.mean(0)).sum() * len(pairs)
    smart_eve = hit / (16 * len(used) * N)
    xor_like = np.mean([all(table[mm, k] == (mm ^ k) for mm in range(16)) for k in used])
    return L, bijective, smart_eve, xor_like


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--key-bits", type=int, default=4)
    ap.add_argument("--key-hold", type=int, default=1)
    ap.add_argument("--eve-weight", type=float, default=1.0)
    ap.add_argument("--no-eve", action="store_true")
    ap.add_argument("--rounds", type=int, default=3_000_000)
    ap.add_argument("--batch", type=int, default=1000)
    ap.add_argument("--warmup", type=int, default=150_000)
    ap.add_argument("--lr", type=float, default=0.5)
    ap.add_argument("--beta", type=float, default=0.002)
    ap.add_argument("--seeds", type=int, default=3)
    ap.add_argument("--penalty", default="linear", choices=["linear", "square"])
    a = ap.parse_args()
    w = 0.0 if a.no_eve else a.eve_weight
    print(f"key_bits {a.key_bits}  key_hold {a.key_hold}  eve_weight {w}  rounds {a.rounds:,}")
    for s in range(a.seeds):
        print(f"seed {s}")
        L, bij, smart, xor = run(s, a.rounds, a.batch, a.key_bits, a.key_hold, w, a.warmup, a.lr, a.beta, True, a.penalty)
        print(f"  end: Bob bits {L[0]:.3f}  Eve bits {L[1]:.3f}  Alice {L[2]:+.3f}  |  code is a 1:1 shuffle "
              f"for {bij:.0%} of keys, a fresh Eve who knew the code would get {smart:.1%} of bits, "
              f"XOR for {xor:.0%} of keys")


if __name__ == "__main__":
    main()
