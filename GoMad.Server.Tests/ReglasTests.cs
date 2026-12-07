using GoMad.Server;

namespace GoMad.Server.Tests;

// Pruebas de las reglas de negocio (docs/REGLAS-DE-NEGOCIO.md). Son funciones puras: no hace falta servidor.

public class ProductRulesTests
{
    [Theory]
    [InlineData("Una cajetilla de tabaco y pan", "tabaco")]
    [InlineData("dos décimos de lotería de navidad", "lotería y apuestas")]
    [InlineData("Una bombona de butano", "bombonas de butano")]
    [InlineData("Las pastillas de la receta de la tensión", "medicamentos con receta")]
    [InlineData("sacar dinero del cajero", "recados que no son compras")]
    public void Detecta_lo_que_no_se_puede_pedir(string text, string category)
    {
        Assert.Contains(ProductRules.FindExcluded(text), e => e.Categoria == category);
    }

    [Theory]
    [InlineData("Una barra de pan de molde, un litro de leche y zumo puro de naranja")]
    [InlineData("Turrón, garrafas de agua y un saco de pienso para el perro")]
    [InlineData("Paracetamol, tiritas y crema de manos de la farmacia")]
    [InlineData("Un paquete de pañuelos y gel de baño")]
    public void La_compra_normal_se_puede_pedir(string text)
    {
        Assert.Empty(ProductRules.FindExcluded(text));
    }

    [Theory]
    [InlineData("Pan y una botella de vino tinto", true)]
    [InlineData("Seis cervezas", true)]
    [InlineData("Una botella de RON y hielo", true)]
    [InlineData("Cerveza sin alcohol y patatas", false)]
    [InlineData("Turrón y pan de molde", false)]
    [InlineData("Leche y galletas", false)]
    public void Detecta_el_alcohol(string text, bool expected)
    {
        Assert.Equal(expected, ProductRules.ContainsAlcohol(text));
    }

    [Theory]
    [InlineData("Una barra de pan, un litro de leche, un paquete de pañuelos, tres cuartos de kilo de carne picada y 12 cajitas de cigarros",
        "Una barra de pan, un litro de leche, un paquete de pañuelos y tres cuartos de kilo de carne picada")]
    [InlineData("Pan y tabaco", "Pan")]
    [InlineData("Una bombona de butano. Leche y huevos", "Leche y huevos")]
    [InlineData("Un décimo de lotería, pan e ir al banco a sacar dinero", "Pan")]
    [InlineData("Leche y galletas", "Leche y galletas")]
    [InlineData("Un paquete de tabaco", "")]
    public void Quita_lo_que_no_se_puede_pedir(string text, string expected)
    {
        var clean = ProductRules.RemoveExcluded(text);
        Assert.True(clean.Complete);
        Assert.Equal(expected, clean.Text);
    }

    [Fact]
    public void Avisa_de_lo_que_ha_quitado()
    {
        var clean = ProductRules.RemoveExcluded("Pan, leche y 12 cajitas de cigarros");
        Assert.Equal("He quitado el tabaco del pedido: se vende en estancos y no forma parte de la compra habitual.",
            ProductRules.ExplainRemoved(clean.Removed));
    }

    [Fact]
    public void Explica_varias_exclusiones_en_una_frase()
    {
        var message = ProductRules.Explain(ProductRules.FindExcluded("tabaco y lotería"));
        Assert.Equal("No podemos llevar tabaco ni lotería y apuestas. Quítalos del pedido.", message);
    }
}

public class ServiceHoursTests
{
    // Propuesta para Galapagar: de lunes a sábado, de 9:00 a 20:00 (hora de España). El 7/12/2026 es lunes.
    readonly ServiceHours hours = new(null);

    static DateTime SpainWinter(int day, int hour) => new(2026, 12, day, hour - 1, 0, 0, DateTimeKind.Utc); // CET = UTC+1

    [Fact]
    public void Abierto_un_miercoles_a_mediodia() =>
        Assert.True(hours.IsOpen(SpainWinter(9, 12)));

    [Fact]
    public void Un_pedido_el_domingo_a_las_22_se_atiende_el_lunes_por_la_manana()
    {
        Assert.False(hours.IsOpen(SpainWinter(6, 22)));
        Assert.Equal("Ahora no hay reparto. Un voluntario lo recogerá a partir de mañana a las 9:00.",
            hours.DeliveryMessage(SpainWinter(6, 22)));
    }

    [Fact]
    public void El_sabado_por_la_noche_se_atiende_el_lunes() =>
        Assert.Equal("Ahora no hay reparto. Un voluntario lo recogerá a partir del lunes a las 9:00.",
            hours.DeliveryMessage(SpainWinter(5, 21)));

    [Fact]
    public void Antes_de_abrir_se_atiende_hoy() =>
        Assert.Equal("Ahora no hay reparto. Un voluntario lo recogerá a partir de hoy a las 9:00.",
            hours.DeliveryMessage(SpainWinter(7, 8)));

    [Fact]
    public void El_horario_se_puede_configurar()
    {
        var weekdays = new ServiceHours(new ServiceHoursConfig { Dias = ["lunes", "martes", "miércoles", "jueves", "viernes"], Apertura = "10:00", Cierre = "14:00" });
        Assert.False(weekdays.IsOpen(SpainWinter(5, 12))); // sábado
        Assert.True(weekdays.IsOpen(SpainWinter(7, 13)));
        Assert.False(weekdays.IsOpen(SpainWinter(7, 14)));
    }
}

public class PricingTests
{
    readonly Pricing pricing = new(new PricingOptions());

    [Fact]
    public void La_comision_de_una_compra_de_20_euros_es_de_1_07() =>
        // Pasarela 1,5 % + 0,25 € sobre el total cobrado + 0,50 € de mantenimiento (respuesta S1: entre 1 y 1,50 €).
        Assert.Equal(1.07m, pricing.Fee(20m));

    [Fact]
    public void La_comision_cubre_exactamente_la_pasarela_y_el_mantenimiento()
    {
        foreach (var purchase in new[] { 5m, 20m, 73.40m, 200m })
        {
            var fee = pricing.Fee(purchase);
            var gateway = (purchase + fee) * 0.015m + 0.25m;
            Assert.InRange(fee - gateway - 0.50m, 0m, 0.011m); // Nunca perdemos dinero; como mucho, un céntimo de redondeo.
        }
    }

    [Fact]
    public void La_reserva_lleva_margen_y_no_pasa_del_maximo()
    {
        Assert.Equal(36m + pricing.Fee(36m), pricing.HoldAmount(30m)); // 30 € + 20 % = 36 €
        Assert.Equal(200m + pricing.Fee(200m), pricing.HoldAmount(190m));
        Assert.Null(pricing.HoldAmount(null));
    }

    [Fact]
    public void El_maximo_por_pedido_es_200_euros()
    {
        Assert.False(pricing.ExceedsMaximum(200m));
        Assert.True(pricing.ExceedsMaximum(200.01m));
        Assert.False(pricing.ExceedsMaximum(null));
    }
}

public class OrderLifecycleTests
{
    static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    static readonly VolunteerSession Lucia = Session("lucia", adult: true);
    static readonly VolunteerSession Carlos = Session("carlos", adult: true);
    static readonly VolunteerSession Marta = Session("marta", adult: false);

    static VolunteerSession Session(string user, bool adult) =>
        new(user, "80634", "Galapagar", ["28260", "28420"], Now.AddHours(12)) { DisplayName = user, IsAdult = adult };

    static Order NewOrder(string text = "pan y leche", string postalCode = "28260") =>
        new NewOrder(Guid.NewGuid(), Now, text, "Carmen", "612345678", postalCode, "Calle Real 3", ClientKey: "clave-del-telefono-de-carmen-0001")
            .ToOrder(Now);

    [Fact]
    public void El_primero_que_lo_acepta_se_lo_queda()
    {
        var accepted = OrderLifecycle.Accept(NewOrder(), Lucia, Now).Updated!;
        Assert.Equal(OrderStatus.Accepted, accepted.Status);
        Assert.Equal(OrderError.Taken, OrderLifecycle.Accept(accepted, Carlos, Now).Error);
    }

    [Fact]
    public void Un_menor_no_puede_aceptar_alcohol()
    {
        var order = NewOrder("pan y una botella de vino");
        Assert.True(order.ContainsAlcohol);
        Assert.Equal(OrderError.Minor, OrderLifecycle.Accept(order, Marta, Now).Error);
        Assert.Null(OrderLifecycle.Accept(NewOrder(), Marta, Now).Error);
    }

    [Fact]
    public void No_se_aceptan_pedidos_de_otro_municipio() =>
        Assert.Equal(OrderError.NotFound, OrderLifecycle.Accept(NewOrder(postalCode: "42330"), Lucia, Now).Error);

    [Fact]
    public void Si_lo_suelta_vuelve_a_estar_disponible()
    {
        var accepted = OrderLifecycle.Accept(NewOrder(), Lucia, Now).Updated!;
        Assert.Equal(OrderError.NotYours, OrderLifecycle.Release(accepted, Carlos).Error);
        var released = OrderLifecycle.Release(accepted, Lucia).Updated!;
        Assert.Equal(OrderStatus.Pending, released.Status);
        Assert.NotNull(OrderLifecycle.Accept(released, Carlos, Now).Updated);
    }

    [Fact]
    public void Solo_lo_entrega_quien_lo_lleva()
    {
        var accepted = OrderLifecycle.Accept(NewOrder(), Lucia, Now).Updated!;
        Assert.Equal(OrderError.Taken, OrderLifecycle.SetDelivered(accepted, Carlos, true, Now).Error);
        var delivered = OrderLifecycle.SetDelivered(accepted, Lucia, true, Now).Updated!;
        Assert.Equal(OrderStatus.Delivered, delivered.Status);
        Assert.Equal("lucia", delivered.DeliveredBy);
    }

    [Fact]
    public void Entregar_uno_sin_aceptar_lo_asigna_a_quien_lo_entrega()
    {
        var delivered = OrderLifecycle.SetDelivered(NewOrder(), Carlos, true, Now).Updated!;
        Assert.Equal("carlos", delivered.AcceptedBy);
    }

    [Fact]
    public void La_persona_puede_cancelar_solo_mientras_nadie_lo_haya_aceptado()
    {
        var order = NewOrder();
        Assert.Equal(OrderError.NotFound, OrderLifecycle.Cancel(order, "otra-clave-que-no-es-la-suya-000", Now).Error);
        Assert.Equal(OrderStatus.Cancelled, OrderLifecycle.Cancel(order, "clave-del-telefono-de-carmen-0001", Now).Updated!.Status);

        var accepted = OrderLifecycle.Accept(order, Lucia, Now).Updated!;
        Assert.Equal(OrderError.AlreadyAccepted, OrderLifecycle.Cancel(accepted, "clave-del-telefono-de-carmen-0001", Now).Error);
    }

    [Fact]
    public void Un_pedido_cancelado_no_se_puede_aceptar()
    {
        var cancelled = OrderLifecycle.Cancel(NewOrder(), "clave-del-telefono-de-carmen-0001", Now).Updated!;
        Assert.Equal(OrderError.Closed, OrderLifecycle.Accept(cancelled, Lucia, Now).Error);
    }

    [Fact]
    public void La_clave_del_telefono_no_se_guarda_en_claro()
    {
        var order = NewOrder();
        Assert.NotNull(order.ClientKeyHash);
        Assert.DoesNotContain("clave-del-telefono", order.ClientKeyHash);
    }

    [Fact]
    public void Las_incidencias_las_anota_quien_lleva_el_pedido()
    {
        var accepted = OrderLifecycle.Accept(NewOrder(), Lucia, Now).Updated!;
        Assert.Equal(OrderError.NotYours, OrderLifecycle.AddIncident(accepted, Carlos, IncidentKind.NoAnswer, null, Now).Error);
        var withIncident = OrderLifecycle.AddIncident(accepted, Lucia, IncidentKind.NoAnswer, "No contesta", Now).Updated!;
        Assert.Single(withIncident.Incidents!);
    }
}
