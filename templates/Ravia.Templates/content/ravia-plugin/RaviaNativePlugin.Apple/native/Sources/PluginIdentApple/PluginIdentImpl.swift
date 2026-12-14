// Scaffolded by Ravia.Compiler — customize this file freely (not overwritten by codegen).
import Foundation

public final class DefaultPluginIdentImpl: PluginIdentImpl, @unchecked Sendable {
    public init() {}

    public func ping(seed: Int32) -> Int32 {
        return seed &+ 1
    }
}
