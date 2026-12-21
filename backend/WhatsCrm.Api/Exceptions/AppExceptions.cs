namespace WhatsCrm.Api.Exceptions;

/// <summary>Exceção base para erros de negócio que devem ser traduzidos em respostas HTTP conhecidas.</summary>
public abstract class AppException : Exception
{
    protected AppException(string message) : base(message)
    {
    }
}

public class UnauthorizedAppException : AppException
{
    public UnauthorizedAppException(string message = "Credenciais inválidas.") : base(message)
    {
    }
}

public class ConflictAppException : AppException
{
    public ConflictAppException(string message) : base(message)
    {
    }
}

public class NotFoundAppException : AppException
{
    public NotFoundAppException(string message = "Recurso não encontrado.") : base(message)
    {
    }
}

/// <summary>O usuário está autenticado, mas o perfil dele não permite a ação (HTTP 403).</summary>
public class ForbiddenAppException : AppException
{
    public ForbiddenAppException(string message = "Você não tem permissão para fazer isso.") : base(message)
    {
    }
}

/// <summary>Dado informado pelo usuário é inválido (HTTP 400).</summary>
public class ValidacaoAppException : AppException
{
    public ValidacaoAppException(string message) : base(message)
    {
    }
}

public class WhatsAppApiException : AppException
{
    public WhatsAppApiException(string message) : base(message)
    {
    }
}
