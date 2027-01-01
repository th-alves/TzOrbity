namespace TzOrbity;

/// <summary>
/// Superfície de água reutilizada a cada quadro: o corpo e o fio de luz. Os pontos são escritos numa coleção solta
/// e trocados de uma vez, para a geometria não ser avisada ponto a ponto. Os contornos passam um pouco das bordas
/// porque quem dá a forma é o recorte.
/// </summary>
internal sealed class WaterWave
{
    const double Bleed = 2, Thread = 1.2, Fade = .08;
    readonly int _nodes;
    readonly Shape _body;
    readonly Shape? _glint;

    internal WaterWave(int nodes, bool glint)
    {
        _nodes = nodes;
        _body = new Shape(nodes + 3);
        if (glint) _glint = new Shape(2 * (nodes + 2));
    }

    internal Geometry Body => _body.Geometry;
    internal Geometry? Glint => _glint?.Geometry;

    /// <summary>Limites do quadro; vem antes dos pontos.</summary>
    internal void Frame(double left, double right, double floor)
    {
        _body.Start(left - Bleed, floor + Bleed);
        _body.Put(_nodes + 2, right + Bleed, floor + Bleed);
        _glint?.Start(left - Bleed, floor + 5 * Bleed);
    }

    /// <summary>Ponto da superfície; <paramref name="height"/> vai de 0 (fundo) a 1 (borda de cima).</summary>
    internal void Put(int node, double x, double height, double top, double size)
    {
        double y = height >= 1 ? top - Bleed : height <= 0 ? top + size + Bleed : top + size * (1 - height);
        // O fio afina até sumir ao encostar na borda de cima ou no fundo.
        double thread = Thread * Math.Clamp(Math.Min(height, 1 - height) / Fade, 0, 1);
        Edge(node + 1, x, y, thread);
        if (node == 0) Edge(0, x - Bleed, y, thread);
        if (node == _nodes - 1) Edge(_nodes + 1, x + Bleed, y, thread);
    }

    // O fio é uma fita: vai pela superfície e volta logo abaixo dela.
    void Edge(int i, double x, double y, double thread)
    {
        _body.Put(i, x, y);
        if (_glint == null) return;
        _glint.Put(i, x, y);
        _glint.Put(2 * _nodes + 3 - i, x, y + thread);
    }

    internal void Commit()
    {
        _body.Commit();
        _glint?.Commit();
    }

    sealed class Shape
    {
        readonly PathFigure _figure = new() { IsClosed = true, IsFilled = true };
        readonly PolyLineSegment _line = new();
        PointCollection _shown, _next;

        internal Shape(int count)
        {
            _shown = Points(count);
            _next = Points(count);
            _line.Points = _shown;
            _figure.Segments.Add(_line);
            Geometry.Figures.Add(_figure);
        }

        internal PathGeometry Geometry { get; } = new();

        static PointCollection Points(int count)
        {
            var points = new PointCollection(count);
            for (int i = 0; i < count; i++) points.Add(default);
            return points;
        }

        internal void Start(double x, double y)
        {
            var at = new Point(x, y);
            if (_figure.StartPoint != at) _figure.StartPoint = at;
        }

        internal void Put(int i, double x, double y) => _next[i] = new Point(x, y);

        internal void Commit()
        {
            _line.Points = _next;
            (_shown, _next) = (_next, _shown);
        }
    }
}
