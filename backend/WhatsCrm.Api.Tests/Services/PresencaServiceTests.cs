using WhatsCrm.Api.Services;

namespace WhatsCrm.Api.Tests.Services;

public class PresencaServiceTests
{
    [Fact]
    public void SemNinguemConectado_NaoHaAtendenteOnline()
    {
        var presenca = new PresencaService();

        Assert.False(presenca.HaAtendenteOnline(Guid.NewGuid()));
    }

    [Fact]
    public void AtendenteConectado_ContaSoParaASuaEmpresa()
    {
        var presenca = new PresencaService();
        var empresaA = Guid.NewGuid();
        var empresaB = Guid.NewGuid();

        presenca.Conectar("conexao-1", empresaA, Guid.NewGuid());

        Assert.True(presenca.HaAtendenteOnline(empresaA));
        Assert.False(presenca.HaAtendenteOnline(empresaB));
    }

    [Fact]
    public void ComDuasAbasAbertas_FecharUmaNaoDeixaAEmpresaOffline()
    {
        var presenca = new PresencaService();
        var empresa = Guid.NewGuid();
        var usuario = Guid.NewGuid();

        presenca.Conectar("aba-1", empresa, usuario);
        presenca.Conectar("aba-2", empresa, usuario);

        presenca.Desconectar("aba-1");
        Assert.True(presenca.HaAtendenteOnline(empresa));

        presenca.Desconectar("aba-2");
        Assert.False(presenca.HaAtendenteOnline(empresa));
    }

    [Fact]
    public void DesconectarQuemNaoEstavaConectado_NaoDaErro()
    {
        var presenca = new PresencaService();
        var empresa = Guid.NewGuid();
        presenca.Conectar("conexao-1", empresa, Guid.NewGuid());

        presenca.Desconectar("conexao-que-nao-existe");
        presenca.Desconectar("conexao-que-nao-existe");

        Assert.True(presenca.HaAtendenteOnline(empresa));
    }
}
