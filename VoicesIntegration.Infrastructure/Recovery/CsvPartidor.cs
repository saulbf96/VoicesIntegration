namespace VoicesIntegration.Infrastructure.Recovery;

// Parte un CSV en pedazos de registros completos (un salto de linea entre comillas no corta)
internal sealed class CsvPartidor(TextReader lector, int caracteresPorPedazo)
{
    private char[] _buffer = new char[Math.Max(16, caracteresPorPedazo)];
    private int _inicio, _fin, _revisado, _ultimoCorte;
    private bool _entreComillas, _inicioDeCampo = true, _comillaRecienCerrada, _terminado;

    // null = se acabo el archivo
    public async Task<string?> SiguienteAsync(bool soloUno, CancellationToken ct)
    {
        while (true)
        {
            var corte = Buscar(soloUno);
            if (corte > _inicio && (soloUno || _terminado || _revisado - _inicio >= caracteresPorPedazo)) return Tomar(corte);
            if (_terminado) return _fin > _inicio ? Tomar(_fin) : null;
            await LlenarAsync(ct);
        }
    }

    // Avanza lo no revisado y devuelve donde termina el ultimo registro completo
    private int Buscar(bool soloUno)
    {
        if (soloUno && _ultimoCorte > _inicio) return _ultimoCorte;
        var b = _buffer;
        for (; _revisado < _fin; _revisado++)
        {
            var ch = b[_revisado];
            if (_entreComillas)
            {
                if (ch == '"') { _entreComillas = false; _comillaRecienCerrada = true; }
                continue;
            }
            if (ch == '"')
            {
                if (_comillaRecienCerrada || _inicioDeCampo) _entreComillas = true;
                _comillaRecienCerrada = false; _inicioDeCampo = false;
                continue;
            }
            _comillaRecienCerrada = false;
            _inicioDeCampo = ch is ',' or '\n' or '\r';
            if (ch != '\n') continue;
            _ultimoCorte = _revisado + 1;
            if (soloUno) { _revisado++; return _ultimoCorte; }
        }
        return _ultimoCorte;
    }

    private string Tomar(int hasta)
    {
        var texto = new string(_buffer, _inicio, hasta - _inicio);
        _inicio = hasta;
        return texto;
    }

    private async Task LlenarAsync(CancellationToken ct)
    {
        if (_inicio > 0)
        {
            Array.Copy(_buffer, _inicio, _buffer, 0, _fin - _inicio);
            _fin -= _inicio; _revisado -= _inicio; _ultimoCorte = Math.Max(0, _ultimoCorte - _inicio); _inicio = 0;
        }
        if (_fin == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
        var n = await lector.ReadBlockAsync(_buffer.AsMemory(_fin), ct);
        if (n == 0) _terminado = true;
        _fin += n;
    }
}
