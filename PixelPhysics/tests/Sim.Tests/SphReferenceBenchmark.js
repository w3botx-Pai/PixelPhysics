"use strict";

const fs = require("node:fs");
const { performance } = require("node:perf_hooks");

const WIDTH = 240;
const HEIGHT = 135;
const MAX_PARTICLES = 3500;
const SUBSTEPS = 3;
const ADAPTIVE_PARTICLE_THRESHOLD = 2200;
const ITERATIONS = 3;
const H = 2.4;
const INV_H = 1 / H;
const REST_SPACING = 1.2;
const GRAVITY = 700;
const MAX_SPEED = 300;
const EPSILON = 0.1;
const XSPH = 0.25;
const MAX_DISPLACEMENT = 0.45;
const WATER_ON_THRESHOLD = 0.45;
const WATER_OFF_THRESHOLD = 0.15;
const FIELD_MIN_FILL = 0.05;
const HEX_ROW_HEIGHT = REST_SPACING * Math.sqrt(3) / 2;
const HASH_WIDTH = Math.ceil(WIDTH / H);
const HASH_HEIGHT = Math.ceil(HEIGHT / H);
const HASH_CELLS = HASH_WIDTH * HASH_HEIGHT;
const INITIAL_PAIR_CAPACITY = MAX_PARTICLES * 20;

function referenceRestDensity() {
    let density = 0;
    for (let row = -6; row <= 6; row++) {
        for (let column = -6; column <= 6; column++) {
            if (column === 0 && row === 0) continue;
            const x = column * REST_SPACING + ((row & 1) ? REST_SPACING / 2 : 0);
            const y = row * HEX_ROW_HEIGHT;
            const distance = Math.sqrt(x * x + y * y);
            if (distance < H) {
                const weight = 1 - distance * INV_H;
                density += weight * weight;
            }
        }
    }
    return density;
}

class ReferenceFluid {
    constructor(state) {
        const hasFloatState = Array.isArray(state.X);
        this.n = hasFloatState ? state.X.length : state.XRaw.length;
        if (this.n > MAX_PARTICLES) throw new Error("benchmark exceeds particle capacity");
        this.rho0 = referenceRestDensity();
        this.x = new Float32Array(MAX_PARTICLES);
        this.y = new Float32Array(MAX_PARTICLES);
        this.vx = new Float32Array(MAX_PARTICLES);
        this.vy = new Float32Array(MAX_PARTICLES);
        this.px = new Float32Array(MAX_PARTICLES);
        this.py = new Float32Array(MAX_PARTICLES);
        this.rho = new Float32Array(MAX_PARTICLES);
        this.lambda = new Float32Array(MAX_PARTICLES);
        this.gx = new Float32Array(MAX_PARTICLES);
        this.gy = new Float32Array(MAX_PARTICLES);
        this.gs = new Float32Array(MAX_PARTICLES);
        this.ax = new Float32Array(MAX_PARTICLES);
        this.ay = new Float32Array(MAX_PARTICLES);
        this.dead = new Uint8Array(MAX_PARTICLES);
        for (let i = 0; i < this.n; i++) {
            this.x[i] = hasFloatState ? state.X[i] : state.XRaw[i] / 65536;
            this.y[i] = hasFloatState ? state.Y[i] : state.YRaw[i] / 65536;
            this.vx[i] = hasFloatState ? state.Vx[i] : state.VxRaw[i] / 65536;
            this.vy[i] = hasFloatState ? state.Vy[i] : state.VyRaw[i] / 65536;
            this.px[i] = this.x[i];
            this.py[i] = this.y[i];
        }
        this.grid = Uint8Array.from(state.Grid);
        this.cellStart = new Int32Array(HASH_CELLS + 1);
        this.cursor = new Int32Array(HASH_CELLS);
        this.cellItems = new Int32Array(MAX_PARTICLES);
        this.cellOf = new Int32Array(MAX_PARTICLES);
        this.pairI = new Int32Array(INITIAL_PAIR_CAPACITY);
        this.pairJ = new Int32Array(INITIAL_PAIR_CAPACITY);
        this.pairK = new Float32Array(INITIAL_PAIR_CAPACITY);
        this.pairUx = new Float32Array(INITIAL_PAIR_CAPACITY);
        this.pairUy = new Float32Array(INITIAL_PAIR_CAPACITY);
        this.pairCount = 0;
        this.pairBufferGrowths = 0;
        this.captureMetrics = false;
        this.lastCandidateChecks = 0;
        this.lastAcceptedPairs = 0;
        this.mask = new Uint8Array(WIDTH * HEIGHT);
        this.previousMask = new Uint8Array(WIDTH * HEIGHT);
        this.count = new Uint8Array(WIDTH * HEIGHT);
        this.field = new Float32Array(WIDTH * HEIGHT);
    }

    step() {
        if (this.captureMetrics) {
            this.lastCandidateChecks = 0;
            this.lastAcceptedPairs = 0;
        }
        const substeps = this.n > ADAPTIVE_PARTICLE_THRESHOLD ? SUBSTEPS - 1 : SUBSTEPS;
        const dt = 1 / 30 / substeps;
        for (let substep = 0; substep < substeps; substep++) this.substep(dt);
        this.rasterize();
    }

    substep(dt) {
        for (let i = 0; i < this.n; i++) {
            this.pushOut(i);
            this.vy[i] += GRAVITY * dt;
            this.px[i] = this.x[i];
            this.py[i] = this.y[i];
            this.moveBy(i, this.vx[i] * dt, this.vy[i] * dt);
        }
        this.buildPairs();
        for (let iteration = 0; iteration < ITERATIONS; iteration++) this.solve();
        const inverseDt = 1 / dt;
        for (let i = 0; i < this.n; i++) {
            this.pushOut(i);
            this.vx[i] = (this.x[i] - this.px[i]) * inverseDt;
            this.vy[i] = (this.y[i] - this.py[i]) * inverseDt;
            this.clampSpeed(i);
        }
        this.viscosity();
    }

    clampSpeed(i) {
        const speedSquared = this.vx[i] * this.vx[i] + this.vy[i] * this.vy[i];
        if (speedSquared > MAX_SPEED * MAX_SPEED) {
            const scale = MAX_SPEED / Math.sqrt(speedSquared);
            this.vx[i] *= scale;
            this.vy[i] *= scale;
        }
    }

    moveBy(i, dx, dy) {
        let x = this.x[i];
        let y = this.y[i];
        const finalX = x + dx;
        const finalY = y + dy;
        if ((finalX | 0) === (x | 0) && (finalY | 0) === (y | 0)) {
            this.x[i] = finalX;
            this.y[i] = finalY;
            return;
        }
        const steps = Math.max(1, Math.ceil(Math.max(Math.abs(dx), Math.abs(dy)) / 0.5));
        const stepX = dx / steps;
        const stepY = dy / steps;
        for (let k = 0; k < steps; k++) {
            let nextX = x + stepX;
            if (!this.solid(Math.floor(nextX), Math.floor(y))) x = nextX;
            let nextY = y + stepY;
            if (!this.solid(Math.floor(x), Math.floor(nextY))) y = nextY;
        }
        this.x[i] = x;
        this.y[i] = y;
    }

    solid(x, y) {
        if (x < 0 || x >= WIDTH || y < 0 || y >= HEIGHT) return true;
        return this.grid[y * WIDTH + x] !== 0;
    }

    pushOut(i) {
        let x = this.x[i];
        let y = this.y[i];
        if (x < 0.001) x = 0.001;
        else if (x > WIDTH - 0.001) x = WIDTH - 0.001;
        if (y < 0.001) y = 0.001;
        else if (y > HEIGHT - 0.001) y = HEIGHT - 0.001;
        const cellX = Math.floor(x);
        const cellY = Math.floor(y);
        if (!this.solid(cellX, cellY)) {
            this.x[i] = x;
            this.y[i] = y;
            return;
        }
        let best = Infinity;
        let bestX = x;
        let bestY = y;
        if (!this.solid(cellX - 1, cellY)) {
            const distance = x - cellX;
            if (distance < best) {
                best = distance;
                bestX = cellX - 0.001;
                bestY = y;
            }
        }
        if (!this.solid(cellX + 1, cellY)) {
            const distance = cellX + 1 - x;
            if (distance < best) {
                best = distance;
                bestX = cellX + 1.001;
                bestY = y;
            }
        }
        if (!this.solid(cellX, cellY - 1)) {
            const distance = y - cellY;
            if (distance < best) {
                best = distance;
                bestX = x;
                bestY = cellY - 0.001;
            }
        }
        if (!this.solid(cellX, cellY + 1)) {
            const distance = cellY + 1 - y;
            if (distance < best) {
                best = distance;
                bestX = x;
                bestY = cellY + 1.001;
            }
        }
        if (best !== Infinity) {
            this.x[i] = bestX;
            this.y[i] = bestY;
            return;
        }
        const oldX = this.px[i];
        const oldY = this.py[i];
        if (!this.solid(Math.floor(oldX), Math.floor(oldY))) {
            this.x[i] = oldX;
            this.y[i] = oldY;
            return;
        }
        let bestDistance = Infinity;
        let freeX = -1;
        let freeY = -1;
        for (let dy = -8; dy <= 8; dy++) {
            for (let dx = -8; dx <= 8; dx++) {
                if (this.solid(cellX + dx, cellY + dy)) continue;
                const distance = dx * dx + dy * dy;
                if (distance < bestDistance) {
                    bestDistance = distance;
                    freeX = cellX + dx;
                    freeY = cellY + dy;
                }
            }
        }
        if (freeX < 0) {
            this.dead[i] = 1;
            this.x[i] = oldX;
            this.y[i] = oldY;
            return;
        }
        this.x[i] = freeX + 0.5;
        this.y[i] = freeY + 0.5;
    }

    buildPairs() {
        this.cellStart.fill(0);
        for (let i = 0; i < this.n; i++) {
            let cellX = (this.x[i] * INV_H) | 0;
            let cellY = (this.y[i] * INV_H) | 0;
            if (cellX >= HASH_WIDTH) cellX = HASH_WIDTH - 1;
            if (cellY >= HASH_HEIGHT) cellY = HASH_HEIGHT - 1;
            const cell = cellY * HASH_WIDTH + cellX;
            this.cellOf[i] = cell;
            this.cellStart[cell + 1]++;
        }
        for (let cell = 0; cell < HASH_CELLS; cell++)
            this.cellStart[cell + 1] += this.cellStart[cell];
        for (let cell = 0; cell < HASH_CELLS; cell++) this.cursor[cell] = this.cellStart[cell];
        for (let i = 0; i < this.n; i++)
            this.cellItems[this.cursor[this.cellOf[i]]++] = i;
        this.pairCount = 0;
        let candidateChecks = 0;
        const radiusSquared = H * H;
        for (let i = 0; i < this.n; i++) {
            const cell = this.cellOf[i];
            const cellX = cell % HASH_WIDTH;
            const cellY = (cell / HASH_WIDTH) | 0;
            for (let gy = cellY - 1; gy <= cellY + 1; gy++) {
                if (gy < 0 || gy >= HASH_HEIGHT) continue;
                for (let gx = cellX - 1; gx <= cellX + 1; gx++) {
                    if (gx < 0 || gx >= HASH_WIDTH) continue;
                    const neighborCell = gy * HASH_WIDTH + gx;
                    for (let item = this.cellStart[neighborCell]; item < this.cellStart[neighborCell + 1]; item++) {
                        const j = this.cellItems[item];
                        if (j <= i) continue;
                        if (this.captureMetrics) candidateChecks++;
                        const dx = this.x[j] - this.x[i];
                        const dy = this.y[j] - this.y[i];
                        if (dx * dx + dy * dy >= radiusSquared) continue;
                        if (this.pairCount === this.pairI.length) this.growPairCapacity();
                        const pair = this.pairCount++;
                        this.pairI[pair] = i;
                        this.pairJ[pair] = j;
                    }
                }
            }
        }
        if (this.captureMetrics) {
            this.lastCandidateChecks += candidateChecks;
            this.lastAcceptedPairs += this.pairCount;
        }
    }

    growPairCapacity() {
        let capacity = this.pairI.length;
        if (capacity === 0) capacity = 1;
        else capacity *= 2;
        const pairI = new Int32Array(capacity);
        const pairJ = new Int32Array(capacity);
        const pairK = new Float32Array(capacity);
        const pairUx = new Float32Array(capacity);
        const pairUy = new Float32Array(capacity);
        pairI.set(this.pairI);
        pairJ.set(this.pairJ);
        pairK.set(this.pairK);
        pairUx.set(this.pairUx);
        pairUy.set(this.pairUy);
        this.pairI = pairI;
        this.pairJ = pairJ;
        this.pairK = pairK;
        this.pairUx = pairUx;
        this.pairUy = pairUy;
        this.pairBufferGrowths++;
    }

    solve() {
        const n = this.n;
        const rho0Inverse = 1 / this.rho0;
        const gradientScaleFactor = 2 * INV_H;
        this.rho.fill(0, 0, n);
        this.gx.fill(0, 0, n);
        this.gy.fill(0, 0, n);
        this.gs.fill(0, 0, n);
        for (let pair = 0; pair < this.pairCount; pair++) {
            const i = this.pairI[pair];
            const j = this.pairJ[pair];
            const dx = this.x[j] - this.x[i];
            const dy = this.y[j] - this.y[i];
            const distanceSquared = dx * dx + dy * dy;
            if (distanceSquared >= H * H) {
                this.pairK[pair] = 0;
                continue;
            }
            let distance = Math.sqrt(distanceSquared);
            let ux;
            let uy;
            if (distance < 1e-4) {
                const angle = ((i * 31 + j) & 7) * (Math.PI / 4);
                ux = Math.cos(angle);
                uy = Math.sin(angle);
                distance = 1e-4;
            } else {
                ux = dx / distance;
                uy = dy / distance;
            }
            const weight = 1 - distance * INV_H;
            const k = gradientScaleFactor * weight;
            this.pairK[pair] = k;
            this.pairUx[pair] = ux;
            this.pairUy[pair] = uy;
            const weightSquared = weight * weight;
            this.rho[i] += weightSquared;
            this.rho[j] += weightSquared;
            this.gx[i] += k * ux;
            this.gy[i] += k * uy;
            this.gx[j] -= k * ux;
            this.gy[j] -= k * uy;
            this.gs[i] += k * k;
            this.gs[j] += k * k;
        }
        for (let i = 0; i < n; i++) {
            const constraint = this.rho[i] * rho0Inverse - 1;
            if (constraint <= 0) {
                this.lambda[i] = 0;
                continue;
            }
            const denominator = (this.gx[i] * this.gx[i] + this.gy[i] * this.gy[i] + this.gs[i])
                * rho0Inverse * rho0Inverse;
            this.lambda[i] = -constraint / (denominator + EPSILON);
        }
        this.ax.fill(0, 0, n);
        this.ay.fill(0, 0, n);
        for (let pair = 0; pair < this.pairCount; pair++) {
            const k = this.pairK[pair];
            if (k === 0) continue;
            const i = this.pairI[pair];
            const j = this.pairJ[pair];
            const scale = (this.lambda[i] + this.lambda[j]) * k * rho0Inverse;
            if (scale === 0) continue;
            const sx = scale * this.pairUx[pair];
            const sy = scale * this.pairUy[pair];
            this.ax[i] += sx;
            this.ay[i] += sy;
            this.ax[j] -= sx;
            this.ay[j] -= sy;
        }
        const maximumSquared = MAX_DISPLACEMENT * MAX_DISPLACEMENT;
        for (let i = 0; i < n; i++) {
            let dx = this.ax[i];
            let dy = this.ay[i];
            const distanceSquared = dx * dx + dy * dy;
            if (distanceSquared === 0) continue;
            if (distanceSquared > maximumSquared) {
                const scale = MAX_DISPLACEMENT / Math.sqrt(distanceSquared);
                dx *= scale;
                dy *= scale;
            }
            this.moveBy(i, dx, dy);
        }
    }

    viscosity() {
        const n = this.n;
        const rho0Factor = XSPH / this.rho0;
        this.ax.fill(0, 0, n);
        this.ay.fill(0, 0, n);
        for (let pair = 0; pair < this.pairCount; pair++) {
            const i = this.pairI[pair];
            const j = this.pairJ[pair];
            const dx = this.x[j] - this.x[i];
            const dy = this.y[j] - this.y[i];
            const distanceSquared = dx * dx + dy * dy;
            if (distanceSquared >= H * H) continue;
            const weight = 1 - Math.sqrt(distanceSquared) * INV_H;
            const factor = rho0Factor * weight * weight;
            const dvx = (this.vx[j] - this.vx[i]) * factor;
            const dvy = (this.vy[j] - this.vy[i]) * factor;
            this.ax[i] += dvx;
            this.ay[i] += dvy;
            this.ax[j] -= dvx;
            this.ay[j] -= dvy;
        }
        for (let i = 0; i < n; i++) {
            this.vx[i] += this.ax[i];
            this.vy[i] += this.ay[i];
        }
    }

    rasterize() {
        this.field.fill(0);
        this.count.fill(0);
        for (let i = 0; i < this.n; i++) {
            if (this.dead[i]) continue;
            const fieldX = this.x[i] - 0.5;
            const fieldY = this.y[i] - 0.5;
            const ix = Math.floor(fieldX);
            const iy = Math.floor(fieldY);
            const wx = fieldX - ix;
            const wy = fieldY - iy;
            this.splat(ix, iy, (1 - wx) * (1 - wy));
            this.splat(ix + 1, iy, wx * (1 - wy));
            this.splat(ix, iy + 1, (1 - wx) * wy);
            this.splat(ix + 1, iy + 1, wx * wy);
            const cellX = Math.floor(this.x[i]);
            const cellY = Math.floor(this.y[i]);
            if (cellX >= 0 && cellX < WIDTH && cellY >= 0 && cellY < HEIGHT)
                this.count[cellY * WIDTH + cellX]++;
        }
        for (let cell = 0; cell < this.mask.length; cell++) {
            if (this.grid[cell] !== 0) {
                this.mask[cell] = 0;
                continue;
            }
            if (this.count[cell] > 0) {
                this.mask[cell] = 1;
                continue;
            }
            const field = this.field[cell];
            const threshold = this.previousMask[cell] ? WATER_OFF_THRESHOLD : WATER_ON_THRESHOLD;
            this.mask[cell] = field >= threshold ? 1 : 0;
        }
        for (let y = 1; y < HEIGHT - 1; y++) {
            for (let x = 1; x < WIDTH - 1; x++) {
                const cell = y * WIDTH + x;
                if (this.mask[cell] || this.grid[cell] !== 0 || this.field[cell] < FIELD_MIN_FILL) continue;
                let neighbors = 0;
                if (this.mask[cell - 1]) neighbors++;
                if (this.mask[cell + 1]) neighbors++;
                if (this.mask[cell - WIDTH]) neighbors++;
                if (this.mask[cell + WIDTH]) neighbors++;
                if (neighbors >= 3) this.mask[cell] = 1;
            }
        }
        this.previousMask.set(this.mask);
    }

    splat(x, y, weight) {
        if (x >= 0 && x < WIDTH && y >= 0 && y < HEIGHT)
            this.field[y * WIDTH + x] += weight;
    }
}

function summarize(samples) {
    samples.sort((a, b) => a - b);
    let total = 0;
    for (let i = 0; i < samples.length; i++) total += samples[i];
    const median = samples[Math.floor(samples.length / 2)];
    const p95 = samples[Math.min(samples.length - 1, Math.ceil(samples.length * 0.95) - 1)];
    const p99 = samples[Math.min(samples.length - 1, Math.ceil(samples.length * 0.99) - 1)];
    return { mean: total / samples.length, median, p95, p99 };
}

const statePath = process.argv[2];
if (!statePath) throw new Error("usage: node SphReferenceBenchmark.js <state.json>");
const state = JSON.parse(fs.readFileSync(statePath, "utf8"));
const runs = 3;
const warmupTicks = 120;
const measuredTicks = 100;
const samples = [];
let finalPairCount = 0;
let finalFluid = null;
let timedPairBufferGrowths = 0;
for (let run = 0; run < runs; run++) {
    if (global.gc) global.gc();
    const fluid = new ReferenceFluid(state);
    for (let tick = 0; tick < warmupTicks; tick++) fluid.step();
    const growthsBeforeMeasurement = fluid.pairBufferGrowths;
    for (let tick = 0; tick < measuredTicks; tick++) {
        const start = performance.now();
        fluid.step();
        samples.push(performance.now() - start);
    }
    finalPairCount = fluid.pairCount;
    timedPairBufferGrowths += fluid.pairBufferGrowths - growthsBeforeMeasurement;
    finalFluid = fluid;
}
const result = summarize(samples);

const candidateSamples = [];
const acceptedPairSamples = [];
const profiledFluid = new ReferenceFluid(state);
for (let tick = 0; tick < warmupTicks; tick++) profiledFluid.step();
profiledFluid.captureMetrics = true;
for (let tick = 0; tick < runs * measuredTicks; tick++) {
    profiledFluid.step();
    candidateSamples.push(profiledFluid.lastCandidateChecks);
    acceptedPairSamples.push(profiledFluid.lastAcceptedPairs);
}
const candidateStats = summarize(candidateSamples);
const pairStats = summarize(acceptedPairSamples);

let maskCells = 0;
let maskHash = 2166136261;
for (const value of finalFluid.mask) {
    if (value) maskCells++;
    maskHash = Math.imul(maskHash ^ value, 16777619) >>> 0;
}
let checksum = 2166136261;
const floatValue = new Float32Array(1);
const floatBits = new Uint32Array(floatValue.buffer);
let maxSpeed = 0;
let totalSpeed = 0;
let positiveConstraints = 0;
let maximumConstraint = 0;
let constraintTotal = 0;
for (let i = 0; i < finalFluid.n; i++) {
    for (const values of [finalFluid.x, finalFluid.y, finalFluid.vx, finalFluid.vy]) {
        floatValue[0] = values[i];
        checksum = Math.imul(checksum ^ floatBits[0], 16777619) >>> 0;
    }
    const speed = Math.hypot(finalFluid.vx[i], finalFluid.vy[i]);
    maxSpeed = Math.max(maxSpeed, speed);
    totalSpeed += speed;
    const constraint = finalFluid.rho[i] / finalFluid.rho0 - 1;
    if (constraint > 0) {
        positiveConstraints++;
        maximumConstraint = Math.max(maximumConstraint, constraint);
        constraintTotal += constraint;
    }
}
console.log(
    `NODE water=${finalFluid.n} runtime=Node-${process.version} workload=core-only ` +
    `measured=${samples.length} warmup=${warmupTicks}x${runs} ` +
    `fluidMean=${result.mean.toFixed(3)}ms fluidMedian=${result.median.toFixed(3)}ms ` +
    `fluidP95=${result.p95.toFixed(3)}ms fluidP99=${result.p99.toFixed(3)}ms ` +
    `pairCandidates=${candidateStats.median}/${candidateStats.p95} ` +
    `acceptedPairsPerTick=${pairStats.median}/${pairStats.p95} finalPairs=${finalPairCount} ` +
    `pairCapacity=${finalFluid.pairI.length} pairBufferGrowths=${finalFluid.pairBufferGrowths} ` +
    `timedPairGrowths=${timedPairBufferGrowths} ` +
    `maskCells=${maskCells} maskHash=${maskHash.toString(16).padStart(8, "0").toUpperCase()} ` +
    `constraintParticles=${positiveConstraints} constraintMax=${maximumConstraint.toFixed(5)} ` +
    `constraintMean=${(positiveConstraints ? constraintTotal / positiveConstraints : 0).toFixed(5)} ` +
    `maxSpeed=${maxSpeed.toFixed(4)} avgSpeed=${(totalSpeed / finalFluid.n).toFixed(4)} ` +
    `stateChecksum=${checksum.toString(16).padStart(8, "0").toUpperCase()} ` +
    `pairArraysBytes=${finalFluid.pairI.byteLength + finalFluid.pairJ.byteLength + finalFluid.pairK.byteLength + finalFluid.pairUx.byteLength + finalFluid.pairUy.byteLength}`
);
