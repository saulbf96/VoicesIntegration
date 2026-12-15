namespace VoicesIntegration.Application.Common.Exceptions;

// La accion choca con el estado actual (usuario repetido, ultimo administrador, ...). Se responde 409 con el mensaje.
public sealed class ConflictoException(string message) : Exception(message);

// Lo que se pidio no existe. Se responde 404 con el mensaje.
public sealed class NoEncontradoException(string message) : Exception(message);
