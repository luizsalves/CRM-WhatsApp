namespace WhatsCrm.Api.Entities;

/// <summary>Último número público entregue para uma empresa, por tipo de registro.</summary>
public class EmpresaSequencia
{
    public const string Usuario = "USUARIO";

    public Guid EmpresaId { get; set; }
    public string Nome { get; set; } = string.Empty;
    public long UltimoValor { get; set; }
}
