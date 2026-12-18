import DiscountReminderCore
import SwiftUI

public struct GroupEditorSheet: View {
    @ObservedObject var viewModel: DashboardViewModel
    @Environment(\.dismiss) private var dismiss

    @State private var newName = ""
    @State private var newColorHex = ItemGroup.paletteHexes[0]
    @State private var newExcludeFromTotal = false

    public init(viewModel: DashboardViewModel) {
        self.viewModel = viewModel
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("Manage Groups")
                    .font(.system(size: 16, weight: .bold))
                Spacer()
                Button("Done") { dismiss() }
                    .buttonStyle(ApplePrimaryPillButtonStyle())
            }

            // Create new group
            VStack(alignment: .leading, spacing: 8) {
                Text("NEW GROUP")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)

                HStack(spacing: 8) {
                    TextField("Group name (e.g. Ski Gear, Gift Ideas)", text: $newName)
                        .textFieldStyle(.roundedBorder)
                        .onSubmit(createGroup)
                    Button("Create", action: createGroup)
                        .buttonStyle(ApplePrimaryPillButtonStyle())
                        .disabled(newName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }

                HStack(spacing: 10) {
                    HStack(spacing: 6) {
                        ForEach(ItemGroup.paletteHexes, id: \.self) { hex in
                            Circle()
                                .fill(Color(hex: hex))
                                .frame(width: 18, height: 18)
                                .overlay(
                                    Circle()
                                        .strokeBorder(.white, lineWidth: newColorHex == hex ? 2 : 0)
                                )
                                .onTapGesture { newColorHex = hex }
                        }
                    }
                    Spacer()
                    Toggle("Exclude from total", isOn: $newExcludeFromTotal)
                        .toggleStyle(.switch)
                        .controlSize(.small)
                        .font(.system(size: 11.5))
                }
            }
            .glassCard(cornerRadius: 12, padding: 12)

            // Existing groups list
            if viewModel.groups.isEmpty {
                Text("No groups created yet.")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .center)
                    .padding(.vertical, 20)
            } else {
                ScrollView {
                    VStack(spacing: 6) {
                        ForEach(viewModel.groups) { group in
                            HStack(spacing: 10) {
                                Circle()
                                    .fill(Color(hex: group.colorHex))
                                    .frame(width: 10, height: 10)
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(group.name)
                                        .font(.system(size: 12.5, weight: .semibold))
                                    Text("\(viewModel.itemCount(for: group.id)) item(s)\(group.excludeFromTotal ? " · Excluded from total" : "")")
                                        .font(.system(size: 10.5))
                                        .foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button {
                                    viewModel.updateGroup(
                                        group,
                                        name: group.name,
                                        colorHex: group.colorHex,
                                        excludeFromTotal: !group.excludeFromTotal
                                    )
                                } label: {
                                    Text(group.excludeFromTotal ? "Include" : "Exclude")
                                        .font(.system(size: 10.5))
                                }
                                .buttonStyle(AppleGlassButtonStyle())

                                Button {
                                    let safe = group.name.replacingOccurrences(of: " ", with: "-")
                                    viewModel.exportJSONBackup(onlyGroupId: group.id, suggestedName: "DiscountReminder-\(safe).json")
                                } label: {
                                    Image(systemName: "square.and.arrow.up")
                                }
                                .buttonStyle(AppleGlassButtonStyle())
                                .help("Export this group as JSON")

                                Button {
                                    viewModel.deleteGroup(group)
                                } label: {
                                    Image(systemName: "trash")
                                        .foregroundStyle(LiquidGlass.appleRed)
                                }
                                .buttonStyle(AppleGlassButtonStyle())
                            }
                            .padding(9)
                            .background(
                                RoundedRectangle(cornerRadius: 10, style: .continuous)
                                    .fill(Color.primary.opacity(0.05))
                            )
                        }
                    }
                }
            }
        }
        .padding(18)
        .frame(width: 480, height: 420)
    }

    private func createGroup() {
        let trimmed = newName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        viewModel.createGroup(name: trimmed, colorHex: newColorHex, excludeFromTotal: newExcludeFromTotal)
        newName = ""
        newExcludeFromTotal = false
    }
}
