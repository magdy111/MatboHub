import Foundation

/// The apps the Builder has made on this Mac. The Hub's own list comes from the catalog inside
/// the app bundle, which only ever names apps that are published; a build made here has no
/// release behind it, so it is recorded separately and shown beside the catalog's apps with
/// nothing to download. Everything in this file lives in the user's own support folder.
enum LocalApps {
    struct Built: Codable {
        var id: String = ""
        var name: String = ""
        var description: String = ""
        var version: String = ""
        var folder: String = ""
        var builtAt: String = ""
        var duration: String = ""
        var icon: String = ""
    }

    static var folder: URL {
        BuilderGate.supportFolder.appendingPathComponent("Builder", isDirectory: true)
    }

    static var file: URL { folder.appendingPathComponent("apps.json") }

    static var iconsFolder: URL { folder.appendingPathComponent("icons", isDirectory: true) }

    static func load() -> [Built] {
        guard let data = try? Data(contentsOf: file) else { return [] }
        return (try? JSONDecoder().decode([Built].self, from: data)) ?? []
    }

    static func save(_ list: [Built]) {
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            try encoder.encode(list).write(to: file, options: .atomic)
        } catch {
            Log.warn("Builder: the list of built apps could not be saved (\(error.localizedDescription))")
        }
    }

    static func find(_ id: String) -> Built? {
        load().first { $0.id == id }
    }

    static func upsert(_ app: Built) {
        var list = load()
        if let index = list.firstIndex(where: { $0.id == app.id }) {
            list[index] = app
        } else {
            list.append(app)
        }
        save(list)
    }

    static func remove(id: String) {
        save(load().filter { $0.id != id })
    }
}
