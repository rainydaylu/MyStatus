import Combine
import Foundation

struct Metric: OptionSet, Hashable, Sendable {
    let rawValue: Int

    static let cpu = Metric(rawValue: 1 << 0)
    static let gpu = Metric(rawValue: 1 << 1)
    static let soc = Metric(rawValue: 1 << 2)
    static let memory = Metric(rawValue: 1 << 3)
    static let disk = Metric(rawValue: 1 << 4)
    static let network = Metric(rawValue: 1 << 5)
    static let sensors = Metric(rawValue: 1 << 6)
    static let battery = Metric(rawValue: 1 << 7)
    static let processes = Metric(rawValue: 1 << 8)
    static let system = Metric(rawValue: 1 << 9)
    static let appEnergy = Metric(rawValue: 1 << 10)
}

/// Owns every reader and calls them from one serial queue. Only what some enabled
/// plugin asked for is read, and most of that only while the panel is open, so a
/// monitoring tool does not become a noticeable load of its own.
final class SystemSampler {
    var onSample: ((SystemSnapshot) -> Void)?
    var onBatteryCalibrationStatus: ((BatteryCalibrationStatus) -> Void)?

    private let queue = DispatchQueue(label: "statusdeck.sampler", qos: .utility)
    private var timer: DispatchSourceTimer?
    private var always: [String: Metric] = [:]
    private var whileVisible: [String: Metric] = [:]
    private var isPanelVisible = false
    private var interval: TimeInterval = 1
    private var tick = 0
    private var snapshot = SystemSnapshot()
    private var lastBatteryRead: TimeInterval = -.infinity
    private let recordsBatteryHistory: Bool
    private lazy var batteryLearning = BatteryLearningStore()
    private var calibrationDetailsVisible = false
    private var lastCalibrationStatusRead: TimeInterval = -.infinity

    private let cpu = CPUReader()
    private let gpu = GPUReader()
    private let memory = MemoryReader()
    private let disk = DiskReader()
    private let network = NetworkReader()
    private let battery = BatteryReader()
    private let processes = ProcessReader()
    private lazy var appEnergy = AppEnergyMonitor(queue: queue) { [weak self] result in
        guard let self else { return }
        self.snapshot.appEnergy = result
        if self.recordsBatteryHistory, self.always.values.contains(where: { $0.contains(.appEnergy) }) {
            self.batteryLearning.recordAppEnergy(result, battery: self.snapshot.battery)
        }
        var update = self.snapshot
        update.sampledMetrics = [.appEnergy]
        self.onSample?(update)
    }
    private lazy var temperatures = TemperatureReader()
    private lazy var smc = SMCClient()
    private lazy var ioReport = IOReportReader()

    init(recordsBatteryHistory: Bool = true) { self.recordsBatteryHistory = recordsBatteryHistory }

    func flushBatteryRecords() {
        guard recordsBatteryHistory else { return }
        queue.sync { batteryLearning.flush() }
    }

    func setBatteryCalibrationEnabled(_ enabled: Bool) {
        UserDefaults.standard.set(enabled, forKey: BatteryCalibrationPreference.key)
        queue.async { [self] in
            batteryLearning.setEnabled(enabled)
            applyBatteryCalibration()
            var update = snapshot
            update.sampledMetrics = []
            onSample?(update)
            publishCalibrationDetails(force: true)
        }
    }

    func setBatteryCalibrationDetailsVisible(_ visible: Bool) {
        queue.async { [self] in
            calibrationDetailsVisible = visible
            if visible { publishCalibrationDetails(force: true) }
        }
    }

    func setBatteryCalibrationMethod(_ method: BatteryCalibrationMethod) {
        UserDefaults.standard.set(method.rawValue, forKey: BatteryCalibrationMethod.key)
        queue.async { [self] in
            applyBatteryCalibration()
            var update = snapshot
            update.sampledMetrics = []
            onSample?(update)
            publishCalibrationDetails(force: true)
        }
    }

    private func publishCalibrationDetails(force: Bool = false) {
        let now = ProcessInfo.processInfo.systemUptime
        guard calibrationDetailsVisible, force || now - lastCalibrationStatusRead >= 59 else { return }
        lastCalibrationStatusRead = now
        onBatteryCalibrationStatus?(batteryLearning.status())
    }

    private func applyBatteryCalibration() {
        snapshot.battery.energyCalibrationEnabled = batteryLearning.isEnabled
        snapshot.battery.energyCalibrationFactor = batteryLearning.appliedFactor
        snapshot.battery.energyCalibrationDate = batteryLearning.isEnabled ? batteryLearning.model.fittedAt : nil
        snapshot.battery.energyCalibrationMethod = BatteryCalibrationMethod.current
        snapshot.battery.appEnergyCalibration = batteryLearning.model.perApp?.coefficients.mapValues(\.factor) ?? [:]
    }

    private func readBattery() {
        lastBatteryRead = ProcessInfo.processInfo.systemUptime
        let value = battery.read()
        if recordsBatteryHistory, always.values.contains(where: { $0.contains(.appEnergy) }) {
            batteryLearning.observe(value)
        }
        snapshot.battery = value
        applyBatteryCalibration()
        publishCalibrationDetails()
    }

    /// What this owner wants. An owner with empty sets has effectively withdrawn.
    func setInterest(owner: String, always newAlways: Metric = [], whilePanelVisible newVisible: Metric = []) {
        queue.async { [self] in
            always[owner] = newAlways.isEmpty ? nil : newAlways
            whileVisible[owner] = newVisible.isEmpty ? nil : newVisible
            reconcile(sampleNow: true)
        }
    }

    func removeInterest(owner: String) {
        setInterest(owner: owner)
    }

    func setPanelVisible(_ visible: Bool) {
        queue.async { [self] in
            guard isPanelVisible != visible else { return }
            if visible, !active.contains(.soc) { ioReport?.reset() }
            isPanelVisible = visible
            if visible { tick = 0 }
            reconcile(sampleNow: visible)
        }
    }

    func setInterval(_ newInterval: TimeInterval) {
        queue.async { [self] in
            guard interval != newInterval else { return }
            interval = newInterval
            restartTimer()
        }
    }

    func refreshVolumes() {
        queue.async { [self] in
            guard active.contains(.disk) else { return }
            snapshot.disk.volumes = disk.volumes()
            var update = snapshot
            update.sampledMetrics = [] // A mount event is not a new I/O rate sample.
            onSample?(update)
        }
    }

    func refreshBattery() {
        queue.async { [self] in
            readBattery()
            snapshot.sampledMetrics = [.battery]
            onSample?(snapshot)
        }
    }

    private var active: Metric {
        var metrics = always.values.reduce(into: Metric()) { $0.formUnion($1) }
        if isPanelVisible { metrics = whileVisible.values.reduce(into: metrics) { $0.formUnion($1) } }
        return metrics
    }

    private func reconcile(sampleNow: Bool) {
        let energyVisible = isPanelVisible && whileVisible.values.contains { $0.contains(.appEnergy) }
        appEnergy.configure(enabled: active.contains(.appEnergy), foreground: energyVisible)
        if active.isEmpty {
            timer?.cancel()
            timer = nil
        } else if timer == nil {
            restartTimer()
        } else if sampleNow {
            sample()
        }
    }

    private func restartTimer() {
        timer?.cancel()
        timer = nil
        guard !active.isEmpty else { return }
        let source = DispatchSource.makeTimerSource(queue: queue)
        source.schedule(deadline: .now(), repeating: interval, leeway: .milliseconds(100))
        source.setEventHandler { [weak self] in self?.sample() }
        source.resume()
        timer = source
    }

    private func sample() {
        defer { tick &+= 1 }
        let metrics = active
        snapshot.sampledMetrics = metrics
        if metrics.contains(.cpu) { snapshot.cpu = cpu.read() }
        if metrics.contains(.memory) { snapshot.memory = memory.read() }
        if metrics.contains(.network) { snapshot.network = network.read() }
        // Slow-changing values are spaced out by multiples of the tick.
        if metrics.contains(.battery) {
            if ProcessInfo.processInfo.systemUptime - lastBatteryRead >= (isPanelVisible ? 5 : 60) { readBattery() }
            else { snapshot.sampledMetrics.remove(.battery) }
        }
        if metrics.contains(.gpu) { snapshot.gpu = gpu.read() }
        if metrics.contains(.soc) {
            // The first read after opening only starts an interval and comes back
            // empty, so the previous values stay up instead of flashing to dashes.
            if tick % (isPanelVisible ? 1 : 10) == 0, let reading = ioReport?.read(), reading != SoCStats() {
                snapshot.soc = reading
            } else {
                snapshot.sampledMetrics.remove(.soc)
            }
        }
        if metrics.contains(.system) {
            snapshot.uptime = SystemControl.uptime()
            snapshot.loadAverage = SystemControl.loadAverage()
        }
        if metrics.contains(.disk) {
            let rates = disk.activity()
            snapshot.disk.readBytesPerSecond = rates.read
            snapshot.disk.writeBytesPerSecond = rates.write
            snapshot.disk.totalReadBytes = rates.totalRead
            snapshot.disk.totalWrittenBytes = rates.totalWrite
            if tick % (isPanelVisible ? 10 : 60) == 0 || snapshot.disk.volumes.isEmpty {
                snapshot.disk.volumes = disk.volumes()
            }
        }
        if metrics.contains(.sensors) {
            if tick % (isPanelVisible ? 2 : 10) == 0 {
                if let temperatures { snapshot.sensors.temperatures = temperatures.read() }
                if let smc {
                    snapshot.sensors.fans = smc.fans()
                    snapshot.sensors.systemWatts = smc.read("PSTR")
                    snapshot.sensors.adapterInputWatts = smc.read("PDTR")
                    snapshot.sensors.displayWatts = smc.read("PDBR")
                }
            } else {
                snapshot.sampledMetrics.remove(.sensors)
            }
        }
        if metrics.contains(.processes), tick % 3 == 0 { snapshot.processes = processes.read() }
        onSample?(snapshot)
    }
}

/// Rolling series behind the graphs.
struct History: Equatable {
    static let capacity = 72

    var cpuUser: [Double] = []
    var cpuSystem: [Double] = []
    var upload: [Double] = []
    var download: [Double] = []
    var gpu: [Double] = []
    var diskActivity = TransferHistory()
    var networkActivity = TransferHistory()
    var memory = MonitorHistory<MemoryStats>()
    var sensors = MonitorHistory<SensorStats>()
    var soc = MonitorHistory<SoCStats>()
    var battery = MonitorHistory<BatteryStats>()

    mutating func append(_ snapshot: SystemSnapshot, includesPanelOnlySeries: Bool) {
        Self.push(snapshot.cpu.user, to: &cpuUser)
        Self.push(snapshot.cpu.system, to: &cpuSystem)
        let now = ProcessInfo.processInfo.systemUptime
        let date = Date()
        if snapshot.sampledMetrics.contains(.network) {
            Self.push(snapshot.network.uploadBytesPerSecond, to: &upload)
            Self.push(snapshot.network.downloadBytesPerSecond, to: &download)
            networkActivity.append(snapshot.network.uploadBytesPerSecond, snapshot.network.downloadBytesPerSecond, at: now)
        }
        if snapshot.sampledMetrics.contains(.disk) {
            diskActivity.append(snapshot.disk.readBytesPerSecond, snapshot.disk.writeBytesPerSecond, at: now)
        }
        if snapshot.sampledMetrics.contains(.memory), snapshot.memory.total > 0 {
            memory.append(snapshot.memory, at: now, date: date)
        }
        if snapshot.sampledMetrics.contains(.sensors) { sensors.append(snapshot.sensors, at: now, date: date) }
        if snapshot.sampledMetrics.contains(.soc) { soc.append(snapshot.soc, at: now, date: date) }
        if snapshot.sampledMetrics.contains(.battery), snapshot.battery.isPresent {
            battery.append(snapshot.battery, at: now, date: date)
        }
        if includesPanelOnlySeries {
            Self.push(snapshot.gpu.utilization, to: &gpu)
        }
    }

    private static func push(_ value: Double, to series: inout [Double]) {
        series.append(value)
        if series.count > capacity { series.removeFirst(series.count - capacity) }
    }
}

/// The main-actor side of the sampler: what views and menu bar icons observe.
@MainActor
final class SystemStore: ObservableObject {
    @Published private(set) var snapshot = SystemSnapshot()
    @Published private(set) var history = History()
    @Published private(set) var batteryCalibration = BatteryCalibrationStatus()

    let sampler: SystemSampler
    let processTransfers = ProcessTransferMonitor()
    private var isPanelVisible = false

    init(recordsBatteryHistory: Bool = true) {
        sampler = SystemSampler(recordsBatteryHistory: recordsBatteryHistory)
        sampler.onSample = { [weak self] snapshot in
            DispatchQueue.main.async {
                MainActor.assumeIsolated { self?.receive(snapshot) }
            }
        }
        sampler.onBatteryCalibrationStatus = { [weak self] status in
            DispatchQueue.main.async {
                MainActor.assumeIsolated { self?.batteryCalibration = status }
            }
        }
    }

    func setPanelVisible(_ visible: Bool) {
        isPanelVisible = visible
        sampler.setPanelVisible(visible)
    }

    private func receive(_ next: SystemSnapshot) {
        snapshot = next
        history.append(next, includesPanelOnlySeries: isPanelVisible)
    }
}
