import SwiftUI

struct SpeedGraph: View {
    var samples: [Double]

    var body: some View {
        GeometryReader { geo in
            let width = geo.size.width
            let height = geo.size.height
            let peak = max(samples.max() ?? 0, 1)
            let step = samples.count > 1 ? width / CGFloat(samples.count - 1) : width
            let points: [CGPoint] = samples.enumerated().map { index, value in
                let x = CGFloat(index) * step
                let y = height - CGFloat(value / peak) * (height - 8) - 3
                return CGPoint(x: x, y: y)
            }

            ZStack(alignment: .topLeading) {
                Path { path in
                    for fraction in [0.25, 0.55, 0.85] {
                        let y = height * CGFloat(fraction)
                        path.move(to: CGPoint(x: 0, y: y))
                        path.addLine(to: CGPoint(x: width, y: y))
                    }
                }
                .stroke(Color.white.opacity(0.08), style: StrokeStyle(lineWidth: 1, dash: [3, 4]))

                Path { path in
                    guard let first = points.first, let last = points.last else { return }
                    path.move(to: CGPoint(x: first.x, y: height))
                    path.addLine(to: first)
                    for point in points.dropFirst() { path.addLine(to: point) }
                    path.addLine(to: CGPoint(x: last.x, y: height))
                    path.closeSubpath()
                }
                .fill(LinearGradient(colors: [T.amber.opacity(0.42), T.orange.opacity(0.02)],
                                     startPoint: .top, endPoint: .bottom))

                Path { path in
                    guard let first = points.first else { return }
                    path.move(to: first)
                    for point in points.dropFirst() { path.addLine(to: point) }
                }
                .stroke(LinearGradient(colors: [Color(red: 1.0, green: 0.788, blue: 0.541), T.orange],
                                       startPoint: .leading, endPoint: .trailing),
                        style: StrokeStyle(lineWidth: 2, lineCap: .round, lineJoin: .round))

                if let last = points.last {
                    Circle()
                        .fill(Color.white)
                        .frame(width: 6, height: 6)
                        .position(last)
                }
            }
        }
        .animation(.easeOut(duration: 0.2), value: samples)
    }
}
